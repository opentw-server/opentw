using System.Collections.Concurrent;
using System.Text.Json;
using OpenTW.Core;
using OpenTW.Data;
using OpenTW.Server;

internal static class AdminLiveEditRecoveryTests
{
    public static async Task RunAsync()
    {
        foreach (var controlFailure in new[] { true, false }) await RecoverAsync(controlFailure);
        await FailedIntentDoesNotApplyAsync();
        foreach (var missing in new[] { false, true }) await InvalidPreparedEditIsAbortedAsync(missing);
        await AdmittedPasswordEditFinishesAfterCallerCancellationAsync();
    }

    private static async Task AdmittedPasswordEditFinishesAfterCallerCancellationAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "opentw-live-edit-cancellation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var clock = new HookClock();
        try
        {
            var game = OpenTwGame.CreateDemo(clock); var player = game.Join("Canceled Edit Caller");
            player.Credits = 100;
            var games = new ConcurrentDictionary<string, OpenTwGame>(); games[game.Key] = game;
            var state = new JsonGameStateStore(Path.Combine(root, "state.json"));
            await state.SaveAsync(games.Values);
            var control = AdminControlStore.Load(state.StatePath);
            await using var saves = new GameStateSaveCoordinator(state, games);
            var administration = Administration(games, saves, control);
            var record = game.ReadLiveRecord("players", player.Id.ToString());
            using var canceled = new CancellationTokenSource();
            clock.OnRead = () => { if (player.Credits == 200) { clock.OnRead = null; canceled.Cancel(); } };
            var result = await administration.EditLiveRecordAsync(game.Key, "players", record.Id, record.Version,
                new(new Dictionary<string, JsonElement>
                {
                    ["Credits"] = JsonSerializer.SerializeToElement(200),
                    ["Password"] = JsonSerializer.SerializeToElement("private-admitted-password")
                }), "cancellation-review", canceled.Token);
            Check(canceled.IsCancellationRequested && Convert.ToInt64(result.Values["Credits"]) == 200 && control.GetPendingActions().Count == 0 && control.GetActivity().Count == 1,
                "admitted live edit finishes its checkpoint and audit after caller cancellation");
            var events = control.GetEventsAfter(0);
            Check(!JsonSerializer.Serialize(events).Contains("private-admitted-password", StringComparison.Ordinal) &&
                !JsonSerializer.Serialize(game.CaptureSnapshot()).Contains("private-admitted-password", StringComparison.Ordinal) &&
                events.Single().Payload.GetProperty("after").GetProperty("Password").GetString() == "[redacted]",
                "live edit password replacement is absent from public events and retained gameplay receipts");
            var loaded = await state.LoadOrCreateDemoAsync();
            var restored = loaded.Games[game.Key];
            Check(restored.VerifyAccountPassword(restored.Join(player.AccountName), "private-admitted-password"),
                "redacted live edit receipt retains the actual updated account password across restart");
        }
        finally { clock.OnRead = null; Directory.Delete(root, true); }
    }

    private static async Task FailedIntentDoesNotApplyAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "opentw-live-edit-admission-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var game = OpenTwGame.CreateDemo(); game.TryGetSector(9, out var sector);
            var originalBeacon = sector!.Beacon;
            var before = game.ReadLiveRecord("sectors", "9");
            var games = new ConcurrentDictionary<string, OpenTwGame>(); games[game.Key] = game;
            var state = new JsonGameStateStore(Path.Combine(root, "state.json"));
            await state.SaveAsync(games.Values);
            var control = AdminControlStore.Load(state.StatePath);
            await using var saves = new GameStateSaveCoordinator(state, games);
            var administration = Administration(games, saves, control);
            Directory.CreateDirectory(control.Path);
            var rejected = false;
            try
            {
                await administration.EditLiveRecordAsync(game.Key, "sectors", "9", before.Version,
                    new(new Dictionary<string, JsonElement> { ["Beacon"] = JsonSerializer.SerializeToElement("Not applied") }),
                    "admission-review", CancellationToken.None);
            }
            catch (IOException) { rejected = true; }
            finally { Directory.Delete(control.Path); }
            Check(rejected && sector.Beacon == originalBeacon && control.GetPendingActions().Count == 0 && control.GetActivity().Count == 0,
                "live edit must persist its intent before changing any field or announcing success");
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task InvalidPreparedEditIsAbortedAsync(bool missing)
    {
        var root = Path.Combine(Path.GetTempPath(), "opentw-live-edit-stale-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var game = OpenTwGame.CreateDemo(); game.TryGetSector(9, out var sector);
            var kind = missing ? "ports" : "sectors";
            var field = missing ? "TreasuryCredits" : "Beacon";
            var record = game.ReadLiveRecord(kind, "9");
            var games = new ConcurrentDictionary<string, OpenTwGame>(); games[game.Key] = game;
            var state = new JsonGameStateStore(Path.Combine(root, "state.json"));
            await state.SaveAsync(games.Values);
            var control = AdminControlStore.Load(state.StatePath);
            await using var saves = new GameStateSaveCoordinator(state, games);
            var changes = new Dictionary<string, JsonElement>
            {
                [field] = missing ? JsonSerializer.SerializeToElement(1234) : JsonSerializer.SerializeToElement("Old proposal")
            };
            var action = new AdministrativeGameAction(Guid.NewGuid(), AdministrativeGameActionKind.PatchLiveRecord,
                LivePatch: new(kind, "9", record.Version, changes));
            await control.BeginActionAsync(new(game.Key, game.UniverseId, "stale-review", action), CancellationToken.None);
            changes[field] = JsonSerializer.SerializeToElement("Caller overwrite");
            var held = control.GetPendingActions().Single().Action.LivePatch!;
            Check(held.Changes[field].GetRawText() != changes[field].GetRawText(), "prepared live edit owns caller values across control commits");
            if (missing) sector!.Port = null; else sector!.Beacon = "Newer gameplay";
            var administration = Administration(games, saves, control);
            await administration.RecoverPendingAdministrationAsync(CancellationToken.None);
            await administration.RecoverPendingAdministrationAsync(CancellationToken.None);
            Check(control.GetPendingActions().Count == 0 && control.GetRevision(game.Key) == 1 && control.GetActivity().Count == 0 &&
                (missing ? sector!.Port is null : sector!.Beacon == "Newer gameplay"),
                "stale or missing live-record recovery discards only the rejected proposal, not newer gameplay");
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task RecoverAsync(bool controlFailure)
    {
        var root = Path.Combine(Path.GetTempPath(), "opentw-live-edit-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var clock = new HookClock();
        try
        {
            var game = OpenTwGame.CreateDemo(clock);
            game.TryGetSector(9, out var sector);
            sector!.Beacon = "Before edit";
            var games = new ConcurrentDictionary<string, OpenTwGame>(); games[game.Key] = game;
            var state = new JsonGameStateStore(Path.Combine(root, "state.json"));
            await state.SaveAsync(games.Values);
            var control = AdminControlStore.Load(state.StatePath); await control.SaveAsync();
            await using var saves = new GameStateSaveCoordinator(state, games, debounce: TimeSpan.FromMinutes(1));
            var administration = Administration(games, saves, control);
            var before = game.ReadLiveRecord("sectors", "9");
            var blocked = controlFailure ? control.Path : state.StatePath;
            clock.OnRead = () =>
            {
                if (sector.Beacon != "Edited beacon") return;
                clock.OnRead = null;
                File.Move(blocked, blocked + ".held"); Directory.CreateDirectory(blocked);
            };
            var rejected = false;
            try
            {
                await administration.EditLiveRecordAsync(game.Key, "sectors", "9", before.Version,
                    new(new Dictionary<string, JsonElement> { ["Beacon"] = JsonSerializer.SerializeToElement("Edited beacon") }),
                    "recovery-review", CancellationToken.None);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException) { rejected = true; }
            finally
            {
                clock.OnRead = null;
                if (Directory.Exists(blocked)) Directory.Delete(blocked);
                if (File.Exists(blocked + ".held")) File.Move(blocked + ".held", blocked);
            }
            Check(rejected && sector.Beacon == "Edited beacon", "failed live-edit persistence reports failure after its live mutation");
            Check(control.GetPendingActions().Count == 1 && control.GetActivity().Count == 0 && control.GetRevision(game.Key) == 1,
                "live edit retains durable intent without announcing an uncheckpointed edit as committed");
            if (controlFailure)
            {
                sector.Beacon = "Later gameplay beacon";
                await saves.FlushAsync(game.Key);
            }
            var loaded = await state.LoadOrCreateDemoAsync();
            var restoredGames = new ConcurrentDictionary<string, OpenTwGame>(loaded.Games);
            var restoredControl = AdminControlStore.Load(state.StatePath);
            await using var restoredSaves = new GameStateSaveCoordinator(state, restoredGames);
            var recovery = Administration(restoredGames, restoredSaves, restoredControl);
            await recovery.RecoverPendingAdministrationAsync(CancellationToken.None);
            await recovery.RecoverPendingAdministrationAsync(CancellationToken.None);
            restoredGames[game.Key].TryGetSector(9, out var restoredSector);
            Check(restoredSector!.Beacon == (controlFailure ? "Later gameplay beacon" : "Edited beacon"),
                "live edit recovers without replacing subsequent gameplay with the old patch");
            Check(restoredControl.GetPendingActions().Count == 0 && restoredControl.GetActivity().Count == 1 && restoredControl.GetRevision(game.Key) == 2,
                "live edit recovery completes exactly one audit entry and revision");
            var runtimeEvent = restoredControl.GetEventsAfter(0).Single();
            var payload = runtimeEvent.Payload;
            Check(runtimeEvent.Type == "game.live-record.changed" && payload.GetProperty("before").GetProperty("Beacon").GetString() == "Before edit" &&
                payload.GetProperty("after").GetProperty("Beacon").GetString() == "Edited beacon",
                "recovered live edit audit retains original before and after values, not later gameplay");
        }
        finally { Directory.Delete(root, true); }
    }

    private static RuntimeGameAdministration Administration(ConcurrentDictionary<string, OpenTwGame> games,
        GameStateSaveCoordinator saves, AdminControlStore control) =>
        new(games, saves, new AdminSessionRegistry((_, _, _) => Task.CompletedTask), control);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
    private sealed class HookClock : TimeProvider
    {
        public Action? OnRead;
        public override DateTimeOffset GetUtcNow() { OnRead?.Invoke(); return DateTimeOffset.UtcNow; }
    }
}
