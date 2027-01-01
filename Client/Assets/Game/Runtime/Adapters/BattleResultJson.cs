using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.App;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Game.Adapters
{
    // The result protocol is independent of SaveSchema. Reuse P29's exact numbers, RNG,
    // start and command representations without sending local progress or pending operations.
    internal sealed class BattleResultJson : IBattleResultEncoder
    {
        internal static readonly BattleResultJson Instance = new();

        private static JObject Project(BattleResultSubmission submission)
        {
            var start = submission.Start;
            var state = SavedState.Capture(submission.Battle);
            state.Progress = null;
            var result = JObject.FromObject(new
            {
                submission.Version, submission.OperationId, submission.Conclusion,
                RulesVersion = BattleSave.CurrentRules, AiVersion = BattleSave.CurrentAi,
                ContentVersion = start.Deployment.ContentVersion, RngVersion = start.RandomAlgorithmVersion,
                ApiVersion = start.Request.Version, Start = SavedStart.Capture(start), State = state
            }, BattleSaveJson.Serializer());
            ((JObject)result["State"]).Remove("Progress");
            return result;
        }

        public string Encode(BattleResultSubmission submission) => Project(submission).ToString(Formatting.None);

        // Local consistency check only. This shares the client Rules implementation and cannot
        // authenticate a device, prove player intent or detect a fabricated but legal transcript.
        internal static ResultRejection Validate(ConfirmedBattle start, PendingBattleResult pending,
            out BattleResultSubmission replay)
        {
            replay = null;
            try
            {
                var input = ContentJson.Read(new UTF8Encoding(false, true).GetBytes(pending.Payload),
                    "battle result", data => data);
                if (input["State"] is not JObject state || state["Reports"] is not JArray reports)
                    return ResultRejection.Malformed;
                var serializer = BattleSaveJson.Serializer();
                if (pending.GameDayId != start.GameDayId ||
                    !JToken.DeepEquals(input["Start"], JObject.FromObject(SavedStart.Capture(start), serializer)))
                    return ResultRejection.StartMismatch;

                // Only command inputs drive the simulation. No client state is restored here.
                var candidate = BattleReplay.Run(start, reports.ToObject<BattleReport[]>(serializer));
                if (candidate == null) return ResultRejection.InvalidCommand;
                if (pending.Conclusion != candidate.Conclusion || !JToken.DeepEquals(input, Project(candidate)))
                    return ResultRejection.ReplayMismatch;
                replay = candidate;
                return ResultRejection.None;
            }
            catch (Exception e) when (e is InvalidDataException || e is JsonException || e is ArgumentException ||
                e is FormatException || e is ArithmeticException || e is InvalidOperationException ||
                e is InvalidCastException || e is NotSupportedException || e is KeyNotFoundException)
            {
                return ResultRejection.Malformed;
            }
        }
    }
}
