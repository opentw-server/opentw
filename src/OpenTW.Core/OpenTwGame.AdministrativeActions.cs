using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTW.Core;

public enum AdministrativeGameActionKind
{
    ClearTavernWall,
    SetObserverEligibility,
    PatchLiveRecord
}

public sealed record AdministrativeLiveRecordPatch(string Kind, string Id, string Version,
    IReadOnlyDictionary<string, JsonElement> Changes);

public sealed record AdministrativeLiveRecordAudit(string Kind, string Id, string UpdatedId,
    IReadOnlyDictionary<string, JsonElement> Before, IReadOnlyDictionary<string, JsonElement> After);

public sealed class AdministrativeGameActionRejectedException(Exception cause)
    : InvalidOperationException("The prepared administration action is no longer valid.", cause);

public sealed record AdministrativeGameAction(
    Guid Id,
    AdministrativeGameActionKind Kind,
    string? AccountName = null,
    bool Enabled = false,
    AdministrativeLiveRecordPatch? LivePatch = null);

public sealed record AdministrativeGameActionReceipt(AdministrativeGameAction Action, int RemovedPosts = 0,
    AdministrativeLiveRecordAudit? LiveEdit = null, string? RequestHash = null)
{
    [JsonIgnore]
    public OpenTwLiveRecord? LiveRecord { get; init; }
}

public sealed partial class OpenTwGame
{
    private AdministrativeGameActionReceipt? _lastAdministrativeActionReceipt;

    public static void ValidateAdministrativeAction(AdministrativeGameAction action) =>
        _ = NormalizeAdministrativeAction(action);

    public static AdministrativeGameAction CaptureAdministrativeAction(AdministrativeGameAction action) =>
        NormalizeAdministrativeAction(action);

    public static bool AdministrativeActionsMatch(AdministrativeGameAction left, AdministrativeGameAction right)
    {
        if (left.Id != right.Id || left.Kind != right.Kind || left.AccountName != right.AccountName || left.Enabled != right.Enabled)
            return false;
        if (left.LivePatch is not { } first) return right.LivePatch is null;
        return right.LivePatch is { } second && first.Kind == second.Kind && first.Id == second.Id && first.Version == second.Version &&
            first.Changes.Count == second.Changes.Count && first.Changes.All(pair =>
                second.Changes.TryGetValue(pair.Key, out var value) && pair.Value.GetRawText() == value.GetRawText());
    }

    public static bool AdministrativeReceiptMatchesRequest(AdministrativeGameActionReceipt receipt, AdministrativeGameAction request) =>
        receipt.Action.Id == request.Id && receipt.Action.Kind == request.Kind && (request.LivePatch is null
            ? AdministrativeActionsMatch(receipt.Action, request)
            : PlayerAccountPassword.Verify(CanonicalActionRequest(request), receipt.RequestHash ?? ""));

    private static string CanonicalActionRequest(AdministrativeGameAction action) => JsonSerializer.Serialize(action with
    {
        LivePatch = action.LivePatch is { } patch ? patch with
        {
            Changes = patch.Changes.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
        } : null
    });

    private static AdministrativeGameAction NormalizeAdministrativeAction(AdministrativeGameAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (action.Id == Guid.Empty || !Enum.IsDefined(action.Kind))
            throw new ArgumentException("Administration action identity or kind is invalid.");
        if (action.Kind == AdministrativeGameActionKind.ClearTavernWall)
            return action with { AccountName = null, Enabled = false, LivePatch = null };
        if (action.Kind == AdministrativeGameActionKind.PatchLiveRecord)
        {
            var patch = action.LivePatch ?? throw new ArgumentException("Live-record changes are required.");
            if (patch.Kind is not ("sectors" or "ports" or "planets" or "players" or "ships") ||
                string.IsNullOrWhiteSpace(patch.Id) || patch.Id.Length > 160 ||
                string.IsNullOrWhiteSpace(patch.Version) || patch.Version.Length > 128 ||
                patch.Changes is null || patch.Changes.Count is < 1 or > 100 ||
                patch.Changes.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > 160 || pair.Value.ValueKind == JsonValueKind.Undefined))
                throw new ArgumentException("Live-record change identity, version or fields are invalid.");
            return action with { AccountName = null, Enabled = false, LivePatch = patch with { Changes = OwnActionValues(patch.Changes) } };
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(action.AccountName);
        return action with { AccountName = NormalizeObserverAccountName(action.AccountName), LivePatch = null };
    }

    public AdministrativeGameActionReceipt ApplyAdministrativeAction(AdministrativeGameAction action)
    {
        action = NormalizeAdministrativeAction(action);
        // Salted, slow request verification lets persisted receipts omit password
        // replacements without introducing a fast offline password fingerprint.
        // Prepare the expensive hash outside the gameplay gate.
        var requestHash = action.LivePatch is null ? null : PlayerAccountPassword.Hash(CanonicalActionRequest(action));
        while (true)
        {
            AdministrativeGameActionReceipt receipt;
            lock (_executionGate)
            {
                if (_lastAdministrativeActionReceipt is not { } previous || previous.Action.Id != action.Id)
                    return ApplyNewAdministrativeAction(action, requestHash);
                receipt = previous;
            }
            if (!AdministrativeReceiptMatchesRequest(receipt, action))
                throw new InvalidOperationException("Administration action identity was reused for a different request.");
            lock (_executionGate)
                if (ReferenceEquals(receipt, _lastAdministrativeActionReceipt)) return receipt;
        }
    }

    private AdministrativeGameActionReceipt ApplyNewAdministrativeAction(AdministrativeGameAction action, string? requestHash)
    {
        var removedPosts = 0;
        AdministrativeLiveRecordAudit? audit = null;
        OpenTwLiveRecord? updated = null;
        if (action.Kind == AdministrativeGameActionKind.ClearTavernWall)
            removedPosts = ClearTavernBathroomWall();
        else if (action.Kind == AdministrativeGameActionKind.PatchLiveRecord)
        {
            var patch = action.LivePatch!;
            OpenTwLiveRecord before;
            try
            {
                before = ReadLiveRecord(patch.Kind, patch.Id);
                ValidateLiveRecordEdit(patch.Kind, patch.Id, patch.Version, patch.Changes);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                // Only a rejection before the first setter can abandon a
                // prepared request without retaining a recovery intent.
                throw new AdministrativeGameActionRejectedException(error);
            }
            updated = EditLiveRecord(patch.Kind, patch.Id, patch.Version, patch.Changes);
            audit = new(patch.Kind, patch.Id, updated.Id,
                CaptureAuditValues(before, patch.Changes.Keys), CaptureAuditValues(updated, patch.Changes.Keys));
            updated = updated with
            {
                Fields = Array.AsReadOnly(updated.Fields.Select(field => field with
                {
                    Options = field.Options is null ? null : Array.AsReadOnly(field.Options.ToArray())
                }).ToArray()),
                Values = new ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>(updated.Values))
            };
        }
        else
            SetObserverEligibility(action.AccountName!, action.Enabled);
        // The action and its receipt share the game gate and checkpoint.
        var retainedAction = action.LivePatch is { } livePatch
            ? action with { LivePatch = livePatch with { Changes = OwnAuditValues(livePatch.Changes) } }
            : action;
        return _lastAdministrativeActionReceipt = new(retainedAction, removedPosts, audit, requestHash) { LiveRecord = updated };
    }

    private static IReadOnlyDictionary<string, JsonElement> OwnActionValues(IReadOnlyDictionary<string, JsonElement> values) =>
        new ReadOnlyDictionary<string, JsonElement>(values.ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), StringComparer.Ordinal));

    private static IReadOnlyDictionary<string, JsonElement> CaptureAuditValues(OpenTwLiveRecord record, IEnumerable<string> fields) =>
        new ReadOnlyDictionary<string, JsonElement>(fields.ToDictionary(field => field, field => JsonSerializer.SerializeToElement(
            field.Contains("Password", StringComparison.OrdinalIgnoreCase) ? "[redacted]" : record.Values.GetValueOrDefault(field)), StringComparer.Ordinal));

    private void RestoreAdministrativeActionReceipt(AdministrativeGameActionReceipt? receipt)
    {
        if (receipt is null) return;
        try
        {
            var action = NormalizeAdministrativeAction(receipt.Action);
            if (receipt.RemovedPosts < 0 || action.Kind != AdministrativeGameActionKind.ClearTavernWall && receipt.RemovedPosts != 0)
                throw new ArgumentException("Administration action receipt has an invalid result.");
            var audit = receipt.LiveEdit;
            if (action.LivePatch is { } patch)
            {
                if (audit is null || audit.Kind != patch.Kind || audit.Id != patch.Id ||
                    !ValidReceiptRequestHash(receipt.RequestHash) ||
                    string.IsNullOrWhiteSpace(audit.UpdatedId) || audit.Before is null || audit.After is null ||
                    audit.Before.Count != patch.Changes.Count || audit.After.Count != patch.Changes.Count ||
                    patch.Changes.Keys.Any(field => !audit.Before.ContainsKey(field) || !audit.After.ContainsKey(field)) ||
                    audit.Before.Values.Concat(audit.After.Values).Any(value => value.ValueKind == JsonValueKind.Undefined))
                    throw new ArgumentException("Live-record receipt has an invalid result.");
                audit = audit with { Before = OwnAuditValues(audit.Before), After = OwnAuditValues(audit.After) };
                action = action with { LivePatch = patch with { Changes = OwnAuditValues(patch.Changes) } };
            }
            else if (audit is not null || receipt.RequestHash is not null) throw new ArgumentException("Unexpected live-record receipt result.");
            _lastAdministrativeActionReceipt = receipt with { Action = action, LiveEdit = audit, LiveRecord = null };
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("Snapshot administration action receipt is invalid.", error);
        }
    }

    private static IReadOnlyDictionary<string, JsonElement> OwnAuditValues(IReadOnlyDictionary<string, JsonElement> values) =>
        new ReadOnlyDictionary<string, JsonElement>(values.ToDictionary(pair => pair.Key, pair =>
            pair.Key.Contains("Password", StringComparison.OrdinalIgnoreCase) ? JsonSerializer.SerializeToElement("[redacted]") : pair.Value.Clone(),
            StringComparer.Ordinal));

    private static bool ValidReceiptRequestHash(string? hash)
    {
        if (hash is null || hash.Length > 200) return false;
        var parts = hash.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || parts[1] != "120000") return false;
        try { return Convert.FromBase64String(parts[2]).Length == 16 && Convert.FromBase64String(parts[3]).Length == 32; }
        catch (FormatException) { return false; }
    }
}
