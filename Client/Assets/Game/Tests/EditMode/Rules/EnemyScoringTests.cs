using System;
using System.Linq;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("AI"), Category("Battle"), Category("Cards"), Category("Turns"), Category("Board")]
    [Category("Combat"), Category("Movement"), Category("Targeting"), Category("Randomness")]
    public sealed class EnemyScoringTests
    {
        // At time zero A waits, the enemy steps A1 -> B1 and B steps A2 -> A1.
        // At 10 both opponents are adjacent and the enemy has no legal destination.
        internal static Battle Example(Vitals a = null, Vitals enemy = null, bool bypass = false,
            int damage = 40, int wait = 16, string hidden = "sword", int seed = 42)
        {
            var wall = new[] { At("B2"), At("C2") };
            var field = new Battlefield(3, 2, wall, wall);
            var first = new UnitDefinition("first", Team.Player, Facing.East, 100);
            var second = new UnitDefinition("second", Team.Player, Facing.West, 100);
            var actor = new UnitDefinition("fighter", Team.Enemy, Facing.East, 100,
                fixedCards: new[] { "step", "attack", "shield" }, basicMoveId: "step");
            var cards = new[]
            {
                new CardDefinition("step", CardAccess.Enemy, null, null, CardEffect.Move, 0, 0, false,
                    new[] { new CardLevel(10, 0) }),
                new CardDefinition("attack", CardAccess.Enemy, null, null, CardEffect.Melee, 1, 1, true,
                    new[] { new CardLevel(4, damage, bypass ? new DirectionalEffect(AttackSide.Rear, bypassShield: true) : null) }),
                new CardDefinition("shield", CardAccess.Enemy, null, null, CardEffect.Shield, 0, 0, false,
                    new[] { new CardLevel(4, 40) }),
                new CardDefinition("sword", CardAccess.Universal, null, CardRarity.Common, CardEffect.Melee, 1, 1, true,
                    new[] { new CardLevel(22, 10) }),
                new CardDefinition("guard", CardAccess.Universal, null, CardRarity.Common, CardEffect.Shield, 0, 0, false,
                    new[] { new CardLevel(22, 10) })
            };
            var catalog = new BattleCatalog(cards, new[] { first, second, actor }, deckSize: 2);
            var setup = new BattleSetup(field, new[]
            {
                new Combatant("A", Team.Player, At("C1"), first.Facing, a ?? new Vitals(100, 50, 0, 50), first.Id),
                new Combatant("E", Team.Enemy, At("A1"), actor.Facing, enemy ?? actor.Vitals, actor.Id),
                new Combatant("B", Team.Player, At("A2"), second.Facing, second.Vitals, second.Id)
            });
            var decks = new[] { first, second }.Select(u => new HeroDeck(u.Id,
                new[] { new CardCopy(u.Id + "1", hidden, 1), new CardCopy(u.Id + "2", hidden, 1) })).ToArray();
            var game = new Battle(new BattleState("example", setup, catalog, decks, decks.SelectMany(d => d.Cards),
                BattleRandom.FromSeed((ulong)seed).Capture(), new TurnRules(waitingCost: wait), handSize: 1));
            Play(game, Wait(game.State.Current));
            Play(game, BasicMove(game.State.Current, "step", At("B1")));
            Play(game, ConfirmFacing(game.State.Current));
            Play(game, EndTurn(game.State.Current));
            Play(game, Move(game.State.Current, game.State.Heroes["B"].Hand.Single().InstanceId, At("A1")));
            Play(game, ConfirmFacing(game.State.Current));
            Play(game, EndTurn(game.State.Current));
            return game;
        }

        [Test]
        public void Decision215TraceScoresBothDecisionsFromTheRealQueue()
        {
            var game = Example();
            var state = game.State;
            Assert.That(state.Order.Select(t => (t.CombatantId, t.ReadyAt)), Is.EqualTo(new[]
            {
                ("E", new BattleTime(10)), ("A", new BattleTime(16)), ("B", new BattleTime(22))
            }));
            Assert.That(state.LegalEnemyActions(), Has.Count.EqualTo(3));
            var scores = state.ScoreEnemyActions();
            foreach (var score in scores) TestContext.WriteLine(score.ToString());
            Assert.That(scores.Select(s => s.Preview.Command.TargetId), Is.EqualTo(new[] { "A", "B", "E" }));
            Assert.That(scores.Select(s => s.EffectValue), Is.EqualTo(new Ratio[] { 60, 40, new Ratio(105, 4) }));
            Assert.That(scores.Select(s => s.Safety), Is.All.EqualTo((Ratio)0));
            Assert.That(scores.Select(s => s.Timing), Is.All.EqualTo((Ratio)80));
            Assert.That(scores.Select(s => s.Preview.NextTurn.ReadyAt), Is.All.EqualTo(new BattleTime(14)));
            Assert.That(scores[2].RecipientThreat, Is.EqualTo((Ratio)75));
            Assert.That(scores.Select(s => s.FinalScore), Is.EqualTo(new Ratio[] { 57, 42, new Ratio(443, 16) }));

            Play(game, scores[0].Preview.Command);
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(10)));
            Assert.That(game.State.TurnCost, Is.EqualTo(new BattleTime(4)));
            var second = game.State.ScoreEnemyActions();
            foreach (var score in second) TestContext.WriteLine(score.ToString());
            Assert.That(second.Select(s => s.Preview.NextTurn.ReadyAt), Is.EqualTo(
                new[] { new BattleTime(18), new BattleTime(18), new BattleTime(18), new BattleTime(14) }));
            Assert.That(second[0].Preview.Order.Any(t => t.CombatantId == "A"), Is.False);
            Assert.That(second[2].RecipientThreat, Is.EqualTo((Ratio)100));
            Assert.That(second[3].Preview.Command.Kind, Is.EqualTo(CommandKind.EndTurn));
            Assert.That(second.Select(s => s.Timing), Is.EqualTo(new Ratio[] { 60, 35, 35, 80 }));
            Assert.That(second.Select(s => s.FinalScore), Is.EqualTo(new Ratio[] { 84, new Ratio(141, 4), 26, 16 }));
        }

        [TestCase(0, 40, 60, 1)]
        [TestCase(20, 35, 1155, 26)]
        [TestCase(40, 30, 135, 4)]
        [TestCase(100, 30, 27, 1)]
        public void NonLethalUsesActualAbsorptionAndAllShieldBeforeTheHit(int shield, int damage, int n, int d)
        {
            var state = Example(a: new Vitals(100, 50, shield, 100)).State;
            var attack = state.ScoreEnemyActions()[0];
            Assert.That(attack.DamageValue, Is.EqualTo((Ratio)damage));
            Assert.That(attack.EffectValue, Is.EqualTo(new Ratio(n, d)));
            var tuned = state.ScoreEnemyActions(new EnemyScoringRules(shieldDamageWeight: 1))[0];
            Assert.That(tuned.DamageValue, Is.EqualTo((Ratio)40));
            Assert.That(tuned.EffectValue, Is.EqualTo(20 + new Ratio(2000, 50 + shield)));
            Assert.That(tuned.Preview.Effects[0].After.Hp, Is.EqualTo(attack.Preview.Effects[0].After.Hp));
        }

        [Test]
        public void NonLethalMaximumRatioIsCappedBeforeCombining()
        {
            var score = Example(a: new Vitals(100, 100, 50, 50), damage: 140).State.ScoreEnemyActions()[0];
            Assert.That(score.EffectValue, Is.EqualTo(new Ratio(1060, 11)));
        }

        [Test]
        public void LethalReplacesDamageValueAndIgnoresOverkill()
        {
            var exact = Example(a: new Vitals(100, 10, 30, 50)).State.ScoreEnemyActions()[0];
            var excess = Example(a: new Vitals(100, 10, 30, 50), damage: int.MaxValue).State;
            var kill = excess.ScoreEnemyActions()[0];
            Assert.That(exact.EffectValue, Is.EqualTo((Ratio)100));
            Assert.That(kill.DamageValue, Is.EqualTo(new Ratio(65, 2)));
            Assert.That(kill.Preview.Effects[0].ExcessDamage, Is.EqualTo(int.MaxValue - 40));
            Assert.That(kill.FinalScore, Is.EqualTo(exact.FinalScore));
            var tuned = excess.ScoreEnemyActions(new EnemyScoringRules(lethalValue: 80))[0];
            Assert.That(tuned.EffectValue, Is.EqualTo((Ratio)80));
            Assert.That(tuned.Preview.Effects[0].Removed, Is.True);

            var survives = Example(a: new Vitals(100, 10, 31, 50)).State.ScoreEnemyActions()[0];
            Assert.That(survives.Preview.Effects[0].After.Hp, Is.EqualTo(1));
            Assert.That(survives.EffectValue, Is.EqualTo(new Ratio(68757, 1064)));
        }

        [TestCase(50, 60)]
        [TestCase(35, 100)]
        public void RearBypassIgnoresBothShieldTerms(int hp, int expected)
        {
            var score = Example(a: new Vitals(100, hp, 40, 50), bypass: true).State.ScoreEnemyActions()[0];
            var hit = score.Preview.Effects.Single();
            Assert.That(hit.BypassShield, Is.True);
            Assert.That(hit.After.Shield, Is.EqualTo(40));
            Assert.That(score.DamageValue, Is.EqualTo((Ratio)Math.Min(40, hp)));
            Assert.That(score.EffectValue, Is.EqualTo((Ratio)expected));
        }

        [TestCase(50, 0, 0, 1)]
        [TestCase(30, 20, 105, 8)]
        [TestCase(25, 25, 525, 32)]
        public void OnlyTheGainWithinActualCapacityScores(int shield, int gain, int n, int d)
        {
            var evaluation = Example(enemy: new Vitals(100, 100, shield, 50)).State.EvaluateEnemyActions();
            var score = evaluation.Scores[2];
            Assert.That(evaluation.Candidates.Contains(score), Is.EqualTo(gain > 0));
            Assert.That(score.Preview.Effects.Single().WastedShield, Is.EqualTo(40 - gain));
            Assert.That(score.BaseShieldValue, Is.EqualTo(new Ratio(3 * gain, 4)));
            Assert.That(score.EffectValue, Is.EqualTo(new Ratio(n, d)));
        }

        [Test]
        public void RolesWeightsAndShieldFactorsAreIndependent()
        {
            var game = Example();
            var state = game.State;
            var normal = state.ScoreEnemyActions();
            var agile = state.ScoreEnemyActions(new EnemyScoringRules(ScoringRole.Agile));
            var protector = state.ScoreEnemyActions(new EnemyScoringRules(ScoringRole.Protector));
            Assert.That(normal[0].Weights.Combine(80, 60, 90), Is.EqualTo(new Ratio(159, 2)));
            Assert.That(agile[0].EffectValue, Is.EqualTo((Ratio)72));
            Assert.That(agile[2].FinalScore, Is.EqualTo(normal[2].FinalScore));
            Assert.That(protector[2].EffectValue, Is.EqualTo((Ratio)21));
            Assert.That(protector[0].FinalScore, Is.EqualTo(normal[0].FinalScore));
            var tuned = new EnemyScoringRules(attack: new ScoreWeights(0, 0, 1), shield: new ScoreWeights(1, 0, 0),
                shieldThreatWeight: 1, shieldGrantWeight: 1, selfShieldWeight: 2, maxHpWeight: 7, currentHpWeight: 3);
            var custom = state.ScoreEnemyActions(tuned);
            Assert.That(custom[0].EffectValue, Is.EqualTo((Ratio)52));
            Assert.That(custom[0].FinalScore, Is.EqualTo((Ratio)80));
            Assert.That(custom[2].FinalScore, Is.EqualTo((Ratio)60));
            Assert.That(state.ScoreEnemyActions(new EnemyScoringRules(shieldThreatWeight: 0))[2].EffectValue,
                Is.EqualTo((Ratio)30));
            Assert.That(state.ScoreEnemyActions(new EnemyScoringRules(shieldGrantWeight: 10, selfShieldWeight: new Ratio(1, 2)))[2]
                .EffectValue, Is.EqualTo((Ratio)50));
            Assert.That(state.ScoreEnemyActions()[0].FinalScore, Is.EqualTo((Ratio)57));
        }

        [Test]
        public void ExactWeightedMeansKeepDifferencesSmallerThanDecimalPrecision()
        {
            var weights = new ScoreWeights(5, 0, 2);
            Assert.That(weights.Combine(80, 60, 90), Is.EqualTo(new Ratio(580, 7)));
            Assert.That(weights.Combine(80, 0, 90), Is.EqualTo(new Ratio(580, 7)));
            Assert.That(new ScoreWeights(5, 3, 2).Combine(80, 60, 90), Is.EqualTo((Ratio)76));
            Assert.That(weights.Combine(0, 0, 0), Is.EqualTo((Ratio)0));
            Assert.That(weights.Combine(100, 100, 100), Is.EqualTo((Ratio)100));
            var tiny = new Ratio(1, System.Numerics.BigInteger.Pow(10, 50));
            var state = Example().State;
            var x = state.ScoreEnemyActions(new EnemyScoringRules(attack: new ScoreWeights(1, 0, tiny)))[0];
            var y = state.ScoreEnemyActions(new EnemyScoringRules(attack: new ScoreWeights(1, 0, 0)))[0];
            Assert.That(x.FinalScore.CompareTo(y.FinalScore), Is.Positive);
            Assert.That(x.FinalScore - y.FinalScore, Is.EqualTo(20 * tiny / (1 + tiny)));
        }

        [Test]
        public void InvalidConfigurationIsRejectedBeforeScoring()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new ScoreWeights(5, -1, 2));
            Assert.Throws<ArgumentException>(() => new ScoreWeights(0, 0, 0));
            Assert.Throws<ArgumentException>(() => new EnemyScoringRules(maxHpWeight: 0, currentHpWeight: 0));
            Assert.Throws<ArgumentException>(() => new EnemyScoringRules(orderWeight: 0, speedWeight: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new EnemyScoringRules(referenceDelay: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new EnemyScoringRules(shieldThreatWeight: new Ratio(11, 10)));
            Assert.Throws<ArgumentOutOfRangeException>(() => new EnemyScoringRules(lethalValue: 101));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ThreatWeights(additionalThreatWeight: -1));
            Assert.Throws<ArgumentException>(() => new ThreatWeights(afterMove: 101));
        }

        [Test]
        public void AlreadyRegisteredHeroWinsATieForThreatAndTimingButNotExposure()
        {
            var tied = Example(wait: 14).State.ScoreEnemyActions()[2];
            var later = Example(wait: 15).State.ScoreEnemyActions()[2];
            var a = tied.Preview.Order.Single(t => t.CombatantId == "A");
            Assert.That(a.ReadyAt, Is.EqualTo(tied.Preview.NextTurn.ReadyAt));
            Assert.That(a.RegistrationOrder, Is.LessThan(tied.Preview.NextTurn.RegistrationOrder));
            Assert.That(tied.RecipientThreat, Is.EqualTo((Ratio)100));
            Assert.That(later.RecipientThreat, Is.EqualTo((Ratio)75));
            Assert.That(tied.Safety, Is.EqualTo(later.Safety));
            Assert.That(tied.Timing, Is.EqualTo((Ratio)55));
            Assert.That(later.Timing, Is.EqualTo((Ratio)80));
        }

        [Test]
        public void EffectiveFractionalCostsAccumulateWithoutAdvancingTheClock()
        {
            var game = EnemyFixture.Bow(rules: new TurnRules(waitingCost: 3),
                configure: json => json["enemies"][1]["speed"] = 150);
            EnemyActionScore Quick(EnemyScoringRules rules = null) =>
                game.State.ScoreEnemyActions(rules).Single(s => s.Preview.Command.FixedCardId == "bandit_arrow");

            var first = Quick();
            Assert.That(first.Preview.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(8, 3)));
            Assert.That(first.Timing, Is.EqualTo(new Ratio(260, 3)));
            Assert.That(Quick(new EnemyScoringRules(referenceDelay: 2)).Timing, Is.EqualTo((Ratio)50));
            Assert.That(Quick(new EnemyScoringRules(referenceDelay: 4, orderWeight: 0)).Timing,
                Is.EqualTo(new Ratio(100, 3)));
            Play(game, first.Preview.Command);
            var second = Quick();
            Assert.That(game.State.Now, Is.EqualTo(BattleTime.Zero));
            Assert.That(second.Preview.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(16, 3)));
            Assert.That(second.Timing, Is.EqualTo(new Ratio(70, 3)));
        }

        [Test]
        public void TerminalHitLeavesNoThreatOrFutureTimeAndNoFurtherScores()
        {
            var game = CombatFixture.Encounter(hero: Vitals.Full(1));
            Assert.That(game.State.ScoreEnemyActions(), Is.Empty);
            Play(game, Wait(game.State.Current));
            var hit = game.State.ScoreEnemyActions().Single(s => s.Preview.Command.FixedCardId == "hit");
            Assert.That(hit.EffectValue, Is.EqualTo((Ratio)100));
            Assert.That(hit.Safety, Is.EqualTo((Ratio)100));
            Assert.That(hit.Timing, Is.EqualTo((Ratio)0));
            Assert.That(hit.Preview.Order, Is.Empty);
            Play(game, hit.Preview.Command);
            Assert.That(game.State.ScoreEnemyActions(), Is.Empty);
        }

        [Test]
        public void ChangingTheHiddenDeckHandDrawPileAndShuffleDoesNotAffectScores()
        {
            var swords = Example().State;
            var guards = Example(hidden: "guard").State;
            var otherSeed = Example(hidden: "guard", seed: 777).State;
            Assert.That(swords.Random.Serialize(), Is.EqualTo(guards.Random.Serialize()));
            Assert.That(swords.Random.Serialize(), Is.Not.EqualTo(otherSeed.Random.Serialize()));
            foreach (var id in new[] { "A", "B" })
            {
                Assert.That(swords.Heroes[id].Hand.Single().Copy.BaseId, Is.EqualTo("sword"));
                Assert.That(guards.Heroes[id].Hand.Single().Copy.BaseId, Is.EqualTo("guard"));
                Assert.That(swords.Heroes[id].DrawPile.Single().Copy.BaseId, Is.EqualTo("sword"));
                Assert.That(guards.Heroes[id].DrawPile.Single().Copy.BaseId, Is.EqualTo("guard"));
            }
            var expected = swords.ScoreEnemyActions();
            foreach (var state in new[] { guards, otherSeed })
            {
                var actual = state.ScoreEnemyActions();
                Assert.That(actual.Select(s => s.ToString()), Is.EqualTo(expected.Select(s => s.ToString())));
                Assert.That(actual[2].RecipientThreat, Is.EqualTo(expected[2].RecipientThreat));
            }
        }

        [Test]
        public void RepeatedScoringKeepsSelectionRngCardZonesCooldownsAndQueueIntact()
        {
            var game = EnemyFixture.Bow();
            var state = game.State;
            var selected = game.Select(EnemyCard(state.Current, "heavy_arrow", "aldric"));
            var before = Snapshot(state);
            var scores = state.ScoreEnemyActions();
            var legal = state.LegalEnemyActions().Where(p => p.Command.Kind == CommandKind.EnemyCard);
            Assert.That(scores.Where(s => s.Preview.Command.Kind == CommandKind.EnemyCard)
                .Select(s => s.Preview.Command.FixedCardId),
                Is.EqualTo(legal.Select(p => p.Command.FixedCardId)));
            for (int i = 0; i < 5; i++)
            {
                var again = new Battle(state).State.ScoreEnemyActions();
                Assert.That(again.Select(s => s.ToString()), Is.EqualTo(scores.Select(s => s.ToString())));
                Assert.That(Snapshot(game.State), Is.EqualTo(before));
            }
            Assert.That(game.Confirm(selected).Applied, Is.True);
            Assert.That(game.State.CardReadyAt("archer", "heavy_arrow"), Is.EqualTo(new BattleTime(15)));
            var after = Snapshot(game.State);
            var remaining = game.State.ScoreEnemyActions();
            Assert.That(remaining.Single(s => s.Preview.Command.Kind == CommandKind.EnemyCard).Preview.Command.FixedCardId,
                Is.EqualTo("bandit_arrow"));
            Assert.That(remaining.Last().Preview.Command.Kind, Is.EqualTo(CommandKind.EndTurn));
            Assert.That(Snapshot(game.State), Is.EqualTo(after));
            Assert.That(Snapshot(state), Is.EqualTo(before));
        }
    }
}
