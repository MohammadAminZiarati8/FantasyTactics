using System;
using System.Linq;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.TestCells;
using static Game.Rules.Tests.TutorialFixture;

namespace Game.Rules.Tests
{
    [Category("Tutorial"), Category("Campaign"), Category("Cards"), Category("Battle"), Category("Combat")]
    [Category("Turns"), Category("Board"), Category("Movement"), Category("Targeting"), Category("Randomness")]
    public sealed class TutorialSelectionTests
    {
        private TutorialFixture data;

        [SetUp]
        public void ReadContent() => data = new TutorialFixture();

        [Test]
        public void OnlyTheConfirmedFirstM1StartIsEligible()
        {
            var ordinary = data.Start();
            Assert.That(ordinary.Opening.Requested, Is.False);
            Assert.That(ordinary.Opening.MissionId, Is.Null);
            var unconfirmed = new TutorialStart("m1", config: data.Config);
            Ordinary(data.Start(unconfirmed), ordinary, TutorialFallback.NotRequested);
            var first = data.Start(data.First);
            Assert.That(first.Opening.Found, Is.True);
            Assert.That(Snapshot(data.Start(data.First)), Is.EqualTo(Snapshot(first)));

            // Defeat, surrender, cancellation and replay all arrive as a new, ineligible start.
            var fresh = new TutorialStart("m1", false, data.Config);
            Ordinary(data.Start(fresh), ordinary, TutorialFallback.NotRequested);
            Ordinary(data.Start(new TutorialStart("m1", true)), ordinary, TutorialFallback.MissingConfiguration);
            Ordinary(data.Start(new TutorialStart("m2", false)), ordinary, TutorialFallback.NotRequested);
            Ordinary(data.Start(new TutorialStart("m2", true, data.Config)), ordinary, TutorialFallback.WrongMission);
            var other = new TutorialConfig("s1", 1, data.Config.Candidates);
            Ordinary(data.Start(new TutorialStart("m1", true, other)), ordinary, TutorialFallback.WrongMission);
            Ordinary(data.Start(new TutorialStart("s1", true, other)), ordinary, TutorialFallback.WrongMission);
            data.Configure();
            Ordinary(data.Start(data.First), ordinary, TutorialFallback.NoValidCandidate);
        }

        [TestCase(1, 2, TutorialFallback.HandTooSmall)]
        [TestCase(4, 1, TutorialFallback.TooFewActions)]
        public void BothCardsAndActionsMustFit(int hand, int actions, TutorialFallback reason)
        {
            Ordinary(data.Start(data.First, hand: hand, actions: actions),
                data.Start(hand: hand, actions: actions), reason);
        }

        [TestCase(0, "aldric", "knight_cut", "D7", "D5", "a05", "a03", 24)]
        [TestCase(1, "lyra", "ranger_shot", "C7", "C6", "l05", "l03", 18)]
        [TestCase(2, "thorgar", "storm_bolt", "E7", "E6", "t05", "t03", 23)]
        public void TeamOrderSelectsTheDeployedHeroIndependentlyOfLeaderAndRoster(int index, string hero,
            string candidate, string from, string to, string move, string hit, int damage)
        {
            var decks = data.Decks;
            (decks[0], decks[index]) = (decks[index], decks[0]);
            data.Update(hero, deployment: "first", facing: Facing.West);
            data.Setup = new BattleSetup(data.Setup.Field, data.Setup.Combatants.Reverse().ToArray());
            var plain = data.Start(leader: null);
            foreach (var leader in data.Setup.Combatants.Where(c => c.Team == Team.Player).Select(c => c.Id).Append(null))
            {
                var state = data.Start(data.First, leader: leader);
                var o = state.Opening;
                Assert.That(state.LeaderId, Is.EqualTo(leader));
                Assert.That(state.Active.Id, Is.EqualTo("first"));
                Assert.That(state.Active.DefinitionId, Is.EqualTo(hero));
                Assert.That(state.Active.Facing, Is.EqualTo(Facing.West));
                Assert.That(o.Identity.ActorId, Is.EqualTo("first"));
                Assert.That(o.Candidate.Id, Is.EqualTo(candidate));
                Assert.That(o.EvaluatedCount, Is.EqualTo(index + 1));
                Assert.That(o.Movement.Origin, Is.EqualTo(At(from)));
                Assert.That(o.Movement.Destination, Is.EqualTo(At(to)));
                Assert.That((o.MovementCard.Copy.CopyId, o.AttackCard.Copy.CopyId), Is.EqualTo((move, hit)));
                Assert.That((o.MovementCard.InstanceId, o.AttackCard.InstanceId), Is.EqualTo((5, 3)));
                Assert.That(o.ProjectedEffect.Effect, Is.EqualTo(index == 0 ? CardEffect.Melee : CardEffect.Ranged));
                Assert.That(state.Order, Is.EqualTo(plain.Order));
                Assert.That(state.Random.Serialize(), Is.EqualTo(plain.Random.Serialize()));
                foreach (var ally in decks.Skip(1))
                    Assert.That(Piles(state.Heroes[ally.HeroId]), Is.EqualTo(Piles(plain.Heroes[ally.HeroId])));
                var game = new Battle(state);
                Play(game, Move(state.Current, o.MovementCard.InstanceId, At(to)));
                Play(game, ConfirmFacing(game.State.Current, Facing.South));
                var attack = Play(game, PlayCard(game.State.Current, o.AttackCard.InstanceId, o.Candidate.TargetId));
                Assert.That(attack.Effects.Single().HpDamage, Is.EqualTo(damage));
                Assert.That(attack.TimeCost, Is.EqualTo(o.Attack.TimeCost));
            }
        }

        [Test]
        public void SavedSlotOrderWinsEvenWhenBothCopiesAreUpgradedAndTheAbilityExhausts()
        {
            var json = CatalogFixture.Json();
            json["heroes"][0]["speed"] = 125;
            json["cards"].Single(c => (string)c["id"] == "sword_cut")["afterUse"] = "Exhaust";
            data = new TutorialFixture(json);
            var first = new CardCopy("a04", "sword_cut", 3);
            var second = new CardCopy("a03", "sword_cut", 2);
            var slots = data.Decks[0].Cards.ToArray();
            slots[0] = first;
            slots[2] = new CardCopy("spare", "short_blade", 1);
            slots[3] = second;
            data.Decks[0] = new HeroDeck("aldric", slots);
            data.Inventory = data.Decks.SelectMany(d => d.Cards).Reverse().ToArray();
            data.Configure(Option(move: "sword_cut"));
            var start = data.Start(data.First, actions: 3, hand: 2);
            var o = start.Opening;
            Assert.That(o.MovementCard.Copy, Is.SameAs(first));
            Assert.That(o.AttackCard.Copy, Is.SameAs(second));
            Assert.That((o.MovementCard.InstanceId, o.AttackCard.InstanceId), Is.EqualTo((1, 4)));
            Assert.That(o.Movement.TimeCost, Is.EqualTo(new BattleTime(16, 5)));
            Assert.That(o.Attack.TimeCost, Is.EqualTo(new BattleTime(4)));
            Assert.That(o.ProjectedEffect.Amount, Is.EqualTo(27));
            Assert.That(o.Attack.ActionsRemaining, Is.EqualTo(1));
            Assert.That(o.Attack.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(36, 5)));
            var game = new Battle(start);
            Play(game, Move(start.Current, 1, At("D5")));
            Play(game, ConfirmFacing(game.State.Current));
            var hit = Play(game, PlayCard(game.State.Current, 4, "m1_enemy_1"));
            Assert.That(hit.Effects.Single().HpDamage, Is.EqualTo(27));
            var z = game.State.Heroes["aldric"];
            Assert.That(z.Hand, Is.Empty);
            Assert.That(z.Graveyard.Single().Copy, Is.SameAs(first));
            Assert.That(z.Exhausted.Single().Copy, Is.SameAs(second));
            Play(game, EndTurn(game.State.Current));
            Assert.That(game.State.Order.Last().ReadyAt, Is.EqualTo(o.Attack.NextTurn.ReadyAt));
            Assert.That(data.Decks[0].Cards, Is.EqualTo(slots));
        }

        [TestCase("guard")]
        [TestCase("sword_cut")]
        public void OwnedCopiesOutsideTheEditedDeckAreUnavailable(string missing)
        {
            var remaining = data.Decks[0].Cards.Where(c => c.BaseId != missing);
            var replacement = new[] { new CardCopy("extra", "short_blade", 1), new CardCopy("extra2", "brace", 1) };
            data.Decks[0] = new HeroDeck("aldric", remaining.Concat(replacement));
            data.Inventory = data.Inventory.Concat(replacement);
            Ordinary(data.Start(data.First), data.Start(), TutorialFallback.NoValidCandidate);
            data.Configure(Option(move: "brace", attack: "short_blade"));
            Assert.That(data.Start(data.First).Opening.Found, Is.True);
        }

        [Test]
        public void SingleAttackCopyIsStillAvailableToTheNextCandidate()
        {
            var invalid = Option("same", "short_blade", "short_blade");
            data.Configure(invalid);
            Ordinary(data.Start(data.First), data.Start(), TutorialFallback.NoValidCandidate);
            data.Configure(invalid, Option(attack: "short_blade"));
            var o = data.Start(data.First).Opening;
            Assert.That(o.Candidate.Id, Is.EqualTo("alternate"));
            Assert.That(o.AttackCard.Copy.CopyId, Is.EqualTo("a02"));
        }

        [TestCase("missing", "sword_cut", "D5", "m1_enemy_1")]
        [TestCase("guard", "missing", "D5", "m1_enemy_1")]
        [TestCase("leather_guard", "sword_cut", "D5", "m1_enemy_1")]
        [TestCase("guard", "quick_shot", "D5", "m1_enemy_1")]
        [TestCase("guard", "brace", "D5", "aldric")]
        [TestCase("guard", "sword_cut", "D5", "missing")]
        [TestCase("guard", "sword_cut", "D6", "lyra")]
        [TestCase("guard", "sword_cut", "C7", "m1_enemy_1")]
        [TestCase("guard", "sword_cut", "D4", "m1_enemy_1")]
        [TestCase("guard", "sword_cut", "D7", "m1_enemy_1")]
        [TestCase("guard", "sword_cut", "B6", "m1_enemy_1")]
        [TestCase("guard", "sword_cut", "Z1", "m1_enemy_1")]
        [TestCase("guard", "sword_cut", "D6", "m1_enemy_1")]
        public void UnavailableOptionPreservesTheExactOrdinaryDeal(string move, string attack, string cell, string target)
        {
            data.Configure(Option(move: move, attack: attack, destination: cell, target: target));
            Ordinary(data.Start(data.First), data.Start(), TutorialFallback.NoValidCandidate);
        }

        [Test]
        public void TargetMustMatchTheActualLivingDeploymentAndBattleMustContinue()
        {
            data.Update("m1_enemy_1", deployment: "other");
            Ordinary(data.Start(data.First), data.Start(), TutorialFallback.NoValidCandidate);
            data.Update("other", vitals: new Vitals(64, 20, 4, 32));
            data.Configure(Option(target: "other"));
            var hit = data.Start(data.First).Opening.ProjectedEffect;
            Assert.That(hit.Removed, Is.True);
            Assert.That(hit.ShieldAbsorbed, Is.EqualTo(4));
            Assert.That(hit.Outcome, Is.EqualTo(BattleOutcome.Ongoing));
            data.Setup = new BattleSetup(data.Setup.Field, data.Setup.Combatants.Take(4).ToArray());
            Ordinary(data.Start(data.First), data.Start(), TutorialFallback.NoValidCandidate);
        }

        [Test]
        public void ProjectedEffectUsesTheTargetsActualCellFacingAndShield()
        {
            var json = CatalogFixture.Json();
            var level = json["cards"].Single(c => (string)c["id"] == "sword_cut")["levels"][0];
            level["directional"] = new Newtonsoft.Json.Linq.JObject
            {
                ["side"] = "Rear", ["amount"] = 31, ["bypassShield"] = true
            };
            data = new TutorialFixture(json);
            data.Update("m1_enemy_1", "E4", facing: Facing.North, vitals: new Vitals(64, 64, 10, 32));
            var start = data.Start(data.First);
            var o = start.Opening;
            Assert.That(o.TargetCell, Is.EqualTo(At("E4")));
            Assert.That(o.ProjectedEffect.ConditionMet, Is.True);
            Assert.That(o.ProjectedEffect.After.Shield, Is.EqualTo(10));
            Assert.That(o.ProjectedEffect.After.Hp, Is.EqualTo(33));
            var game = new Battle(start);
            Play(game, Move(start.Current, 5, At("D5")));
            Play(game, ConfirmFacing(game.State.Current, Facing.West));
            var hit = Play(game, PlayCard(game.State.Current, 3, "m1_enemy_1"));
            Assert.That(hit.Effects.Single().HpDamage, Is.EqualTo(o.ProjectedEffect.HpDamage));
            data.Update("m1_enemy_1", facing: Facing.South);
            var front = data.Start(data.First).Opening.ProjectedEffect;
            Assert.That(front.ConditionMet, Is.False);
            Assert.That((front.After.Hp, front.After.Shield), Is.EqualTo((50, 0)));
        }

        [Test]
        public void HeroRestrictionIsIndependentOfAccessAndTeamOrder()
        {
            data.Configure(Option(move: "brace", attack: "short_blade", hero: "lyra"));
            Ordinary(data.Start(data.First), data.Start(), TutorialFallback.NoValidCandidate);
            data.Configure(Option(move: "brace", attack: "sling", destination: "C6", hero: "aldric"));
            (data.Decks[0], data.Decks[1]) = (data.Decks[1], data.Decks[0]);
            Ordinary(data.Start(data.First), data.Start(), TutorialFallback.NoValidCandidate);
        }

        [Test]
        public void SwappingStartsUsesRealRangeAndMovementSettings()
        {
            var json = CatalogFixture.Json();
            json["heroes"][0]["movementRange"] = 2;
            data = new TutorialFixture(json);
            data.Setup = new BattleSetup(data.Setup.Field, data.Setup.Combatants.Select(c =>
                c.Team == Team.Enemy || c.Id == "thorgar" ? c : new Combatant(c.Id, c.Team,
                    At(c.Id == "aldric" ? "C7" : "D7"), c.Facing, c.Vitals)).ToArray());
            Ordinary(data.Start(data.First), data.Start(), TutorialFallback.NoValidCandidate);
            var diagonal = data.Start(data.First, movement: new MovementRules(directions: 8));
            Assert.That(diagonal.Opening.Movement.Path, Is.EqualTo(new[] { At("C7"), At("C6"), At("D5") }));
            data.Configure(Option(destination: "C5"));
            var adjacent = data.Start(data.First);
            Assert.That(adjacent.Opening.Movement.Path, Is.EqualTo(new[] { At("C7"), At("C6"), At("C5") }));
            var orthogonal = new TargetingRules(meleePattern: MeleePattern.Orthogonal);
            Ordinary(data.Start(data.First, targeting: orthogonal), data.Start(targeting: orthogonal),
                TutorialFallback.NoValidCandidate);
        }

        [Test]
        public void AnObstacleCanMakeAnInRangeEmptyDestinationUnreachable()
        {
            data.Update("m1_enemy_2", "D6");
            Ordinary(data.Start(data.First), data.Start(), TutorialFallback.NoValidCandidate);
            var allowed = data.Start(data.First, movement: new MovementRules(passEnemies: true));
            Assert.That(allowed.Opening.Movement.Path, Is.EqualTo(new[] { At("D7"), At("D6"), At("D5") }));
        }

        [Test]
        public void RangedSightIsCheckedAfterMovingBothIntoAndOutOfCover()
        {
            (data.Decks[0], data.Decks[1]) = (data.Decks[1], data.Decks[0]);
            data.Configure(Option(move: "brace", attack: "quick_shot", destination: "B7", target: "m1_enemy_2"));
            Assert.That(data.Setup.Field.HasLineOfSight(At("B7"), At("B2")), Is.False);
            Ordinary(data.Start(data.First), data.Start(), TutorialFallback.NoValidCandidate);
            data.Configure(Option(move: "brace", attack: "quick_shot", destination: "D6", target: "m1_enemy_1"));
            data.Update("m1_enemy_2", "D5");
            var blocked = new TargetingRules(combatantsBlockSight: true);
            Assert.That(data.Start(data.First).Opening.Found, Is.True);
            Ordinary(data.Start(data.First, targeting: blocked), data.Start(targeting: blocked),
                TutorialFallback.NoValidCandidate);
            data.Update("m1_enemy_2", "C6");
            Assert.That(new TargetingQuery(data.Setup, data.Catalog, blocked)
                .Evaluate("lyra", "quick_shot", 1, "m1_enemy_1").Rejection, Is.EqualTo(TargetRejection.BlockedSight));
            Assert.That(data.Start(data.First, targeting: blocked).Opening.Found, Is.True);
        }

        [Test]
        public void InvalidUnderlyingInputsStillFailEvenWhenThereIsNoCandidate()
        {
            data.Configure();
            Assert.Throws<ArgumentOutOfRangeException>(() => data.Start(data.First, hand: 0));
            Assert.Throws<ArgumentException>(() => data.Start(data.First, leader: "m1_enemy_1"));
            var owned = data.Inventory;
            data.Inventory = owned.Skip(1);
            Assert.Throws<ArgumentException>(() => data.Start(data.First));
            data.Inventory = owned.Append(new CardCopy("extra", "guard", 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => data.Start(data.First));
            data.Inventory = owned;
            var deck = data.Decks[0];
            data.Decks[0] = new HeroDeck("aldric", deck.Cards.Take(11).Append(data.Decks[1].Cards[2]));
            Assert.Throws<ArgumentException>(() => data.Start(data.First));
            data.Decks[0] = deck;
            data.Setup = new BattleSetup(data.Setup.Field, data.Setup.Combatants.Skip(1).ToArray());
            Assert.Throws<ArgumentException>(() => data.Start(data.First));
        }
    }
}
