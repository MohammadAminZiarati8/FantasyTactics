using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Adapters;
using NUnit.Framework;

namespace Game.App.Tests
{
    // P17's synthetic receipts (custom IDs, facings and inventories) are test fixtures only.
    internal static class SessionInputs
    {
        internal static ConfirmedBattle SampleM1(this BattleContent content, string id, ulong seed, bool first)
        {
            var plan = content.PrepareDeployment("m1");
            return content.BindConfirmed(id, plan.MissionId, plan.LeaderId, plan.TeamOrder,
                content.StarterInventory, seed, first);
        }

        internal static ConfirmedBattle BindConfirmed(this BattleContent content, string id, string mission,
            string leader, IEnumerable<SavedHero> heroes, IEnumerable<OwnedCard> copies, ulong seed,
            bool first, BattleSettings settings = null)
        {
            var request = new BattleStartRequest("fixture", id, mission, leader, heroes);
            return content.BindConfirmed(id, request, DateTimeOffset.UnixEpoch, content.BuildDeployment(request),
                copies, seed, first, settings ?? new BattleSettings());
        }
    }

    [Category("Session"), Category("App"), Category("Campaign"), Category("Tutorial"), Category("Battle"),
     Category("Cards"), Category("Turns"), Category("Combat"), Category("Board"), Category("Movement"),
     Category("Targeting"), Category("Randomness")]
    public abstract class SessionFixture
    {
        protected const string Id = "battle1";
        protected const string Enemy = "m1_enemy_1";
        protected static readonly CellPosition D5 = new(3, 4);
        protected static readonly CellPosition D7 = new(3, 6);
        protected const string Dealt = "1:1:1:000000000000002a:2b421fd940840365:c8faef12c5590254:799ed76d5e8400b0";

        protected sealed class Probe : IBattleStore
        {
            public readonly InMemoryBattleStore Memory = new();
            public IBattleResultEncoder ResultEncoder => Memory.ResultEncoder;
            public PendingBattleResult PendingFor(string accountId) => Memory.PendingFor(accountId);
            public StoreStatus CommitReceipt(PendingBattleResult expected, BattleReceipt receipt) =>
                Memory.CommitReceipt(expected, receipt);
            public Action BeforeCommit;
            public Action<string> Trace;
            public int Creates, Writes, Attempts;
            public StoredBattle Latest
            {
                get { Memory.Read(Id, out var value); return value; }
            }
            public StoreStatus Read(string id, out StoredBattle latest) => Memory.Read(id, out latest);

            public StoreStatus Create(StoredBattle value)
            {
                var status = Memory.Create(value);
                if (status == StoreStatus.Success) Creates++;
                Trace?.Invoke($"create {value.BattleId} r{value.Revision} {status}");
                return status;
            }

            public StoreStatus Commit(string id, long revision, StoredBattle next)
            {
                System.Threading.Interlocked.Increment(ref Attempts);
                BeforeCommit?.Invoke();
                var status = Memory.Commit(id, revision, next);
                if (status == StoreStatus.Success) System.Threading.Interlocked.Increment(ref Writes);
                Trace?.Invoke($"store {id} expected={revision} next={next.Revision} {status}");
                return status;
            }
        }

        protected BattleContent Content;
        protected ConfirmedBattle Input;
        protected Probe Store;
        protected BattleSession Session;
        protected BattleSnapshot Current => Session.Current;
        protected BattleKey Key => Current.Key;
        protected Rules.BattleState State => Store.Latest.State;

        [OneTimeSetUp]
        public void Load()
        {
            Content = ReadContent();
            Input = Content.SampleM1(Id, 42, true);
        }

        protected static BattleContent ReadContent(Func<string, string> changeCatalog = null,
            Func<string, string> changeCampaign = null)
        {
#if UNITY_EDITOR
            var root = Path.Combine(UnityEngine.Application.dataPath, "..", "..", "Content");
#else
            var root = AppContext.BaseDirectory;
#endif
            byte[] Bytes(string name) => File.ReadAllBytes(Path.Combine(root, name + ".json"));
            var catalog = Bytes("Battle-Catalog");
            var utf8 = System.Text.Encoding.UTF8;
            if (changeCatalog != null) catalog = utf8.GetBytes(changeCatalog(utf8.GetString(catalog)));
            var campaign = Bytes("Campaign-Fields");
            if (changeCampaign != null) campaign = utf8.GetBytes(changeCampaign(utf8.GetString(campaign)));
            return BattleContent.Parse(campaign, catalog, Bytes("Tutorial-Opening"));
        }

        [SetUp]
        public void Reset() => Store = new Probe();

        protected void Start(ConfirmedBattle input = null)
        {
            var opened = BattleSession.Create(Store, input ?? Input);
            Assert.That(opened.Status, Is.EqualTo(StoreStatus.Success));
            Session = opened.Session;
        }

        protected BattleSession Resume()
        {
            var result = BattleSession.Resume(Store, Id);
            Assert.That(result.Status, Is.EqualTo(StoreStatus.Success));
            Assert.That(result.Session.Current, Is.SameAs(Current));
            Assert.That(result.Session.Selection, Is.Null);
            return result.Session;
        }

        protected static string Cards(IEnumerable<Rules.BattleCard> cards) =>
            string.Join(" ", cards.Select(c => c.Copy.CopyId));

        protected static string Hand(BattleSnapshot view, string owner = "aldric") =>
            string.Join(" ", view.Heroes[owner].Hand.Select(c => c.CopyId));

        protected static string Zones(Rules.CardZones z) =>
            $"H[{Cards(z.Hand)}] D[{Cards(z.DrawPile.Reverse())}] G[{Cards(z.Graveyard)}] X[{Cards(z.Exhausted)}]";

        protected static string Describe(Rules.BattleState s) =>
            $"{s.Id} r{s.Revision} {s.Active?.Id} leader={s.LeaderId} {s.Phase} {s.PendingFacing} {s.Outcome} " +
            $"actions={s.ActionsRemaining} exchanges={s.ExchangesUsed} now={s.Now} cost={s.TurnCost} " +
            $"plays={s.Performance.PlayerCardPlays} kills={s.Performance.DefeatedEnemies} {s.Random.Serialize()}\n" +
            string.Join(" ", s.Order.Select(e => $"{e.CombatantId}@{e.ReadyAt}#{e.RegistrationOrder}")) + "\n" +
            string.Join(" ", s.Setup.Participants.Select(c => $"{c.Id}/{c.DefinitionId}@{CellPosition.From(c.Position)}" +
                $"/{c.Facing} HP={c.Vitals.Hp} S={c.Vitals.Shield}")) + "\n" +
            string.Join("\n", s.Heroes.Select(p => $"{p.Key} {Zones(p.Value)}"));

        protected static void Conserved(Rules.BattleState state)
        {
            var all = state.Heroes.Values.SelectMany(z =>
                z.Hand.Concat(z.DrawPile).Concat(z.Graveyard).Concat(z.Exhausted)).ToArray();
            Assert.That(all.Select(c => c.InstanceId), Is.EquivalentTo(Enumerable.Range(1, 36)));
            Assert.That(all.Select(c => c.Copy.CopyId).Distinct().Count(), Is.EqualTo(36));
        }

        protected CommittedChanges Apply(BattleRequest request, bool direct = false)
        {
            var before = Current;
            var attempt = direct ? Session.Execute(request) : Session.Confirm(Session.Select(request));
            Assert.That(attempt.Applied, Is.True, $"{attempt.Rejection} {attempt.TargetRejection} {attempt.Storage}");
            Assert.That(attempt.Changes.Before, Is.SameAs(before));
            Assert.That(attempt.Changes.After, Is.SameAs(Current));
            Assert.That(Current.Revision, Is.EqualTo(before.Revision + 1));
            Assert.That(Session.Selection, Is.Null);
            return attempt.Changes;
        }

        protected void Reject(Submission result, Rejection reason)
        {
            Assert.That(result.Rejection, Is.EqualTo(reason));
            Assert.That(result.Changes, Is.Null);
            Assert.That(result.Storage, Is.Null);
        }
    }
}
