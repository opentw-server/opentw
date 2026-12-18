using System.Text.Json;
using OpenTW.Core;

namespace OpenTW.Server;

internal sealed record AdminLiveEditRequest(IReadOnlyDictionary<string, JsonElement> Changes);

internal sealed partial class RuntimeGameAdministration
{
    public OpenTwGameRankingSnapshot GetRankings(string key) => GetExisting(key).CaptureRankings(includeClosed: true);
    public OpenTwLivePage ListLiveRecords(string key, string kind, string? search, int offset, int limit) =>
        GetExisting(key).ListLiveRecords(kind, search, offset, limit);
    public OpenTwLiveRecord ReadLiveRecord(string key, string kind, string id) => GetExisting(key).ReadLiveRecord(kind, id);

    public async Task<OpenTwLiveRecord> EditLiveRecordAsync(string key, string kind, string id, string version,
        AdminLiveEditRequest request, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Changes is null) throw new ArgumentException("Changes are required.");
        if (request.Changes.Count is < 1 or > 100) throw new ArgumentException("Supply 1 to 100 changed fields.");
        var action = OpenTwGame.CaptureAdministrativeAction(new(Guid.NewGuid(), AdministrativeGameActionKind.PatchLiveRecord,
            LivePatch: new(kind, id, version, request.Changes)));
        await _mutationLock.WaitAsync(cancellationToken);
        try
        {
            var game = GetExisting(key);
            game.ValidateLiveRecordEdit(kind, id, version, action.LivePatch!.Changes);
            await _saveCoordinator.FlushAsync(key, cancellationToken);
            var pending = await _controlStore.BeginActionAsync(new(game.Key, game.UniverseId, actor, action), cancellationToken);
            // Once admitted durably, finish or leave an intent for recovery rather
            // than abandoning an applied edit when its HTTP caller disconnects.
            var result = await ApplyPendingActionAsync(pending, CancellationToken.None);
            return result.Receipt.LiveRecord ?? throw new InvalidOperationException("Live edit result is unavailable.");
        }
        finally { _mutationLock.Release(); }
    }
}
