using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Game.App;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Game.Adapters
{
    public sealed partial class LocalGameBackend
    {
        // Trusted adapter state, stored separately from client checkpoints. Never accept this
        // through SubmitResult. Restoring a decision does not execute a second settlement.
        private sealed class Registration
        {
            public SavedStart Start;
            public LocalBattleDecision Decision;
        }

        private JObject Capture() => JObject.FromObject(new
        {
            Version = 1,
            Registrations = starts.Values.OrderBy(s => s.RequestId, StringComparer.Ordinal).Select(start =>
                new Registration
                {
                    Start = SavedStart.Capture(start),
                    Decision = decisions.TryGetValue(start.BattleId, out var decision) ? decision : null
                })
        }, BattleSaveJson.Serializer());

        public byte[] ExportState()
        {
            lock (starts) return Encoding.UTF8.GetBytes(Capture().ToString(Formatting.None));
        }

        public static LocalGameBackend RestoreState(byte[] bytes, BattleContent content,
            Func<DateTimeOffset> clock = null, Func<ulong> seed = null, BattleSettings settings = null,
            IEnumerable<OwnedCard> inventory = null)
        {
            var service = new LocalGameBackend(content, clock, seed, settings, inventory);
            var data = ContentJson.Read(bytes, "local backend", root => root);
            if (data["Registrations"] is not JArray rows || !JToken.DeepEquals(data["Version"], new JValue(1)))
                throw new InvalidDataException("Unknown local backend snapshot.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows.ToObject<Registration[]>(BattleSaveJson.Serializer()))
            {
                var start = row?.Start?.Restore();
                if (start == null || !ids.Add(start.BattleId) || !service.starts.TryAdd(start.RequestId, start))
                    throw new InvalidDataException("Invalid or duplicate registration.");
                if (start.MissionId == "m1") service.startedM1.Add(start.AccountId);
                if (row.Decision == null) continue;
                var submission = row.Decision.Submission;
                var receipt = row.Decision.Receipt;
                var effect = row.Decision.ExperimentalEffect;
                if (submission == null || receipt == null || start.BattleId != submission.BattleId ||
                    start.AccountId != submission.AccountId || !receipt.Matches(start.AccountId, start.BattleId,
                        BattleResultSubmission.OperationFor(start.BattleId), start.GameDayId, submission.Conclusion) ||
                    submission.OperationId != receipt.OperationId ||
                    (effect != null) != (receipt.Decision is BattleConclusion.Victory or BattleConclusion.Defeat) ||
                    (effect != null && (effect.GameDayId != start.GameDayId || effect.PlayerCardPlays < 0 ||
                        effect.DefeatedEnemies < 0 || effect.Victories != (receipt.Decision == BattleConclusion.Victory ? 1 : 0))))
                    throw new InvalidDataException("Inconsistent local decision.");
                service.decisions.Add(start.BattleId, row.Decision);
            }
            if (!JToken.DeepEquals(data, service.Capture()))
                throw new InvalidDataException("Incomplete local backend snapshot.");
            return service;
        }
    }
}
