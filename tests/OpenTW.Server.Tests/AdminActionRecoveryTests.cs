using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using OpenTW.Core;
using OpenTW.Data;
using OpenTW.Server;

internal static class AdminActionRecoveryTests
{
    public static async Task RunAsync()
    {
        foreach (var wall in new[] { false, true })
        foreach (var controlFailure in new[] { true, false })
            await RecoverAction(wall, controlFailure);
    }

    private static async Task RecoverAction(bool wall, bool controlFailure)
    {
        var root = Path.Combine(Path.GetTempPath(), "opentw-admin-action-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var clock = new HookClock();
        try
        {
            var game = OpenTwGame.CreateDemo(clock);
            if (wall)
                game = OpenTwGame.RestoreSnapshot(game.CaptureSnapshot() with
                {
                    TavernWall = [new("Old author", ["Old first post"]), new("Old author", ["Old second post"])]
                }, clock);
            var games = new ConcurrentDictionary<string, OpenTwGame>();
            games["A"] = game;
            var state = new JsonGameStateStore(Path.Combine(root, "state.json"));
            await state.SaveAsync(games.Values);
            var control = AdminControlStore.Load(state.StatePath);
            await control.SaveAsync();
            await using var saves = new GameStateSaveCoordinator(state, games, debounce: TimeSpan.FromMinutes(1));
            var administration = Administration(games, saves, control);
            var blocked = controlFailure ? control.Path : state.StatePath;
            clock.OnRead = () =>
            {
                if (!(wall ? Wall(game).Count == 0 : game.IsObserverEligibleAccount("Recovery Observer"))) return;
                clock.OnRead = null;
                File.Move(blocked, blocked + ".held");
                Directory.CreateDirectory(blocked);
            };
            try
            {
                var rejected = false;
                try
                {
                    if (wall) await administration.ClearTavernBathroomWallAsync("A", "A", CancellationToken.None);
                    else await administration.SetObserverEligibilityAsync("A", "Recovery Observer", true, CancellationToken.None);
                }
                catch (IOException) { rejected = true; }
                Check(rejected, "storage failure is reported for the applied administration action");
            }
            finally
            {
                clock.OnRead = null;
                Directory.Delete(blocked);
                File.Move(blocked + ".held", blocked);
            }
            using (var persisted = JsonDocument.Parse(await File.ReadAllTextAsync(control.Path)))
                Check(persisted.RootElement.TryGetProperty("pendingActions", out var pending) && pending.GetArrayLength() == 1,
                    "applied action retains a private durable intent when its checkpoint or audit commit fails");

            if (controlFailure && wall)
            {
                Wall(game).Add(new OpenTwTavernPostSnapshot("Later writer", ["New post after the clear"]));
                await saves.FlushAsync("A");
            }
            var loaded = await state.LoadOrCreateDemoAsync();
            var restoredGames = new ConcurrentDictionary<string, OpenTwGame>(loaded.Games);
            var restoredControl = AdminControlStore.Load(state.StatePath);
            await using var restoredSaves = new GameStateSaveCoordinator(state, restoredGames);
            var recovery = Administration(restoredGames, restoredSaves, restoredControl);
            await recovery.RecoverPendingAdministrationAsync(CancellationToken.None);
            var restored = restoredGames["A"];
            if (wall)
                Check(Wall(restored).Count == (controlFailure ? 1 : 0),
                    "wall recovery does not repeat a committed clear or erase later gameplay posts");
            else
                Check(restored.IsObserverEligibleAccount("Recovery Observer"), "observer eligibility recovers across process state reload");
            await recovery.RecoverPendingAdministrationAsync(CancellationToken.None);
            Check(restoredControl.GetRevision("A") == 2 && restoredControl.GetActivity().Count == 1,
                "action recovery completes one revision and audit entry without replaying the action");
            var after = await state.LoadOrCreateDemoAsync();
            Check(wall ? Wall(after.Games["A"]).Count == Wall(restored).Count : after.Games["A"].IsObserverEligibleAccount("Recovery Observer"),
                "recovered action and any later gameplay are durably checkpointed");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static IList Wall(OpenTwGame game) =>
        (IList)typeof(OpenTwGame).GetField("_tavernWall", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(game)!;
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
