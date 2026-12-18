using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTW.Server;

internal enum AdminRole { GameAdmin, ServerAdmin, SystemAdmin }

internal sealed record AdminIdentity(
    string Id, string UserName, string DisplayName, AdminRole Role,
    string[] GameKeys, bool Enabled, int Version)
{
    public bool CanManageSystem => Role == AdminRole.SystemAdmin;
    public bool CanCreateGames => Role != AdminRole.GameAdmin;
    public bool CanManageGame(string? key) => Role != AdminRole.GameAdmin ||
        (key is not null && GameKeys.Contains(key, StringComparer.OrdinalIgnoreCase));
}

internal sealed record AdminAccountRecord(AdminIdentity Identity, string Salt, string PasswordHash);
internal sealed record AdminServerSettings(
    string ServerName,
    string ServerAdmin,
    string AdminContact,
    long Revision,
    bool PublicOnlineNamesVisible = true);
internal sealed record AdminIdentitySnapshot(int SchemaVersion, AdminServerSettings Settings, AdminAccountRecord[] Accounts);
internal sealed record AdminAccountUpdate(
    string UserName, string DisplayName, AdminRole Role, string[]? GameKeys,
    bool Enabled, string? Password, int Version = 0);

// Stored separately from game configuration/export data. Sessions resolve current permissions on every request.
internal sealed class AdminIdentityStore
{
    private const int PasswordIterations = 600_000;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly object gate = new();
    private readonly string path;
    private AdminIdentitySnapshot snapshot;

    private AdminIdentityStore(string path, AdminIdentitySnapshot snapshot)
    {
        this.path = path;
        this.snapshot = snapshot;
    }

    public static AdminIdentityStore Load(string statePath, string initialUser, string initialPassword)
    {
        var path = Path.GetFullPath(statePath) + ".web-admin.json";
        if (File.Exists(path))
        {
            var saved = JsonSerializer.Deserialize<AdminIdentitySnapshot>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidDataException("Administrator identity file is empty.");
            if (saved.SchemaVersion != 1 || saved.Settings is null || saved.Accounts is null ||
                !saved.Accounts.Any(a => a.Identity.Enabled && a.Identity.CanManageSystem))
                throw new InvalidDataException("Administrator identity file is invalid. Refusing to reset accounts.");
            return new AdminIdentityStore(path, saved);
        }
        var identity = new AdminIdentity(Guid.NewGuid().ToString("N"), initialUser,
            "Administrator", AdminRole.SystemAdmin, [], true, 1);
        var initial = new AdminIdentitySnapshot(1,
            new AdminServerSettings("OpenTW", "Server administrator", "", 1),
            [WithPassword(identity, initialPassword)]);
        var store = new AdminIdentityStore(path, initial);
        store.Persist(initial);
        return store;
    }

    public AdminServerSettings Settings { get { lock (gate) return snapshot.Settings; } }
    public AdminIdentity[] Accounts { get { lock (gate) return snapshot.Accounts.Select(a => Copy(a.Identity)).ToArray(); } }
    public AdminIdentity? Find(string id)
    {
        lock (gate) return snapshot.Accounts.FirstOrDefault(a => a.Identity.Id == id) is { } account ? Copy(account.Identity) : null;
    }

    public AdminIdentity? Authenticate(string? userName, string? password)
    {
        AdminAccountRecord? account;
        lock (gate) account = snapshot.Accounts.FirstOrDefault(a =>
            a.Identity.Enabled && string.Equals(a.Identity.UserName, userName, StringComparison.OrdinalIgnoreCase));
        if (account is null || password is null || password.Length > 1024) return null;
        var hash = Hash(password, Convert.FromBase64String(account.Salt));
        return CryptographicOperations.FixedTimeEquals(hash, Convert.FromBase64String(account.PasswordHash))
            ? Copy(account.Identity) : null;
    }

    public AdminServerSettings UpdateSettings(AdminServerSettings update)
    {
        lock (gate)
        {
            if (update.Revision != snapshot.Settings.Revision)
                throw new InvalidOperationException("Server settings changed. Refresh before saving again.");
            var settings = new AdminServerSettings(
                RequiredText(update.ServerName, "Server name", 80),
                RequiredText(update.ServerAdmin, "Server admin", 100),
                (update.AdminContact ?? "").Trim(),
                snapshot.Settings.Revision + 1,
                update.PublicOnlineNamesVisible);
            if (settings.AdminContact.Length > 200) throw new ArgumentException("Admin contact is too long.");
            Persist(snapshot with { Settings = settings });
            return settings;
        }
    }

    public AdminIdentity SaveAccount(string? id, AdminAccountUpdate update, IEnumerable<string> availableGameKeys)
    {
        lock (gate)
        {
            var previous = id is null ? null : snapshot.Accounts.FirstOrDefault(a => a.Identity.Id == id)
                ?? throw new KeyNotFoundException("Web account not found.");
            if (previous is not null && previous.Identity.Version != update.Version)
                throw new InvalidOperationException("This account changed. Reload it before saving.");
            var userName = RequiredText(update.UserName, "Login", 64);
            if (!userName.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
                throw new ArgumentException("Login may contain letters, numbers, dots, underscores and hyphens.");
            if (!Enum.IsDefined(update.Role)) throw new ArgumentException("Choose a valid access level.");
            if (snapshot.Accounts.Any(a => a.Identity.Id != id &&
                string.Equals(a.Identity.UserName, userName, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("That login already exists.");
            var keys = update.Role == AdminRole.GameAdmin
                ? (update.GameKeys ?? []).Select(k => RequiredText(k, "Game key", 12).ToUpperInvariant()).Distinct().ToArray() : [];
            if (keys.Except(availableGameKeys, StringComparer.OrdinalIgnoreCase).Any())
                throw new ArgumentException("Assign only games that exist on this server.");
            var identity = new AdminIdentity(id ?? Guid.NewGuid().ToString("N"), userName,
                RequiredText(update.DisplayName, "Display name", 100), update.Role, keys,
                update.Enabled, (previous?.Identity.Version ?? 0) + 1);
            AdminAccountRecord account;
            if (!string.IsNullOrEmpty(update.Password))
            {
                if (update.Password.Length is < 8 or > 1024)
                    throw new ArgumentException("New passwords must contain 8 to 1024 characters.");
                account = WithPassword(identity, update.Password);
            }
            else account = previous is null
                ? throw new ArgumentException("A password is required for a new web account.")
                : previous with { Identity = identity };
            var accounts = snapshot.Accounts.Where(a => a.Identity.Id != id).Append(account).ToArray();
            if (!accounts.Any(a => a.Identity.Enabled && a.Identity.CanManageSystem))
                throw new InvalidOperationException("Keep at least one enabled System admin to avoid locking out the server.");
            Persist(snapshot with { Accounts = accounts });
            return Copy(identity);
        }
    }

    private void Persist(AdminIdentitySnapshot next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporaryPath = path + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(temporaryPath, options))
        {
            JsonSerializer.Serialize(stream, next, JsonOptions);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporaryPath, path, overwrite: true);
        snapshot = next;
    }

    private static string RequiredText(string? value, string label, int maximum)
    {
        var result = value?.Trim() ?? "";
        if (result.Length < 1 || result.Length > maximum) throw new ArgumentException($"{label} must be 1 to {maximum} characters.");
        return result;
    }

    private static AdminAccountRecord WithPassword(AdminIdentity identity, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(32);
        return new(identity, Convert.ToBase64String(salt), Convert.ToBase64String(Hash(password, salt)));
    }

    private static byte[] Hash(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, PasswordIterations, HashAlgorithmName.SHA256, 32);

    private static AdminIdentity Copy(AdminIdentity identity) => identity with { GameKeys = identity.GameKeys.ToArray() };
}
