using System;
using System.Linq;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.CombatFixture;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("Combat"), Category("Battle"), Category("Cards"), Category("Turns"), Category("Board")]
    [Category("Movement"), Category("Targeting"), Category("Randomness")]
    public sealed class CombatResolutionTests
    {
        [TestCase(100, 0, 60, 0)]
        [TestCase(100, 15, 75, 0)]
        [TestCase(100, 50, 100, 10)]
        [TestCase(40, 0, 0, 0)]
        [TestCase(10, 15, 0, 0)]
        public void DamageCommandTraceSeparatesAbsorptionActualLossAndOverkill(int hp, int shield, int left, int armor)
        {
            var target = new Vitals(100, hp, shield, 50);
            var game = Encounter(foe: target);
            Trace(game.State, "Start");
            var command = PlayCard(game.State.Current, 1, "foe");
            Trace(game.State, "Preview", game.Select(command));
            var hit = Play(game, command, true).Effects.Single();
            Assert.That(hit.Order, Is.Zero);
            Assert.That(hit.Effect, Is.EqualTo(CardEffect.Melee));
            Assert.That(hit.Card, Is.SameAs(game.State.Catalog.Cards["cut"]));
            Assert.That(hit.Instance.InstanceId, Is.EqualTo(1));
            Assert.That(hit.Before, Is.SameAs(target));
            Assert.That((hit.BaseAmount, hit.Amount, hit.Level), Is.EqualTo((40, 40, 1)));
            Assert.That((hit.After.Hp, hit.After.Shield), Is.EqualTo((left, armor)));
            Assert.That(hit.ShieldAbsorbed, Is.EqualTo(shield - armor));
            Assert.That(hit.HpDamage, Is.EqualTo(hp - left));
            Assert.That(hit.ExcessDamage, Is.EqualTo(Math.Max(0, 40 - shield - hp)));
            Assert.That(hit.IsLethal, Is.EqualTo(left == 0));
            Assert.That(hit.Removed, Is.EqualTo(left == 0));
            Assert.That(game.State.Performance.DefeatedEnemies, Is.EqualTo(left == 0 ? 1 : 0));
            Assert.That((target.Hp, target.Shield), Is.EqualTo((hp, shield)));
        }

        [Test]
        public void TwoEligibleHeroesShareTheSameDamageAndOnlyConsumeTheirOwnInstances()
        {
            var first = Encounter(ally: Vitals.Full(100));
            var second = new Battle(first.State);
            var a = Play(first, PlayCard(first.State.Current, 1, "foe")).Effects.Single();
            Play(second, Wait(second.State.Current));
            Play(second, EnemyCard(second.State.Current, "hit", "hero"));
            Play(second, EndTurn(second.State.Current));
            var b = Play(second, PlayCard(second.State.Current, 9, "foe")).Effects.Single();
            Assert.That((a.ActorId, b.ActorId), Is.EqualTo(("hero", "ally")));
            Assert.That(a.Card, Is.SameAs(b.Card));
            Assert.That((a.After.Hp, b.After.Hp), Is.EqualTo((60, 60)));
            Assert.That(second.State.Heroes["hero"].Hand.Count, Is.EqualTo(8));
            Assert.That(first.State.Heroes["ally"].Hand.Count, Is.EqualTo(8));
        }

        [Test]
        public void ShieldAbsorbsConsecutiveHitsAndBypassLeavesTheSameStartingShieldIntact()
        {
            var game = Encounter(foe: Vitals.Full(100).GrantShield(50));
            var first = Play(game, PlayCard(game.State.Current, 5, "foe")).Effects.Single();
            Assert.That((first.After.Hp, first.After.Shield, first.ShieldAbsorbed), Is.EqualTo((100, 30, 20)));
            var second = Play(game, PlayCard(game.State.Current, 1, "foe")).Effects.Single();
            Assert.That((second.Before.Hp, second.Before.Shield), Is.EqualTo((100, 30)));
            Assert.That((second.After.Hp, second.After.Shield, second.HpDamage), Is.EqualTo((90, 0, 10)));

            game = Encounter(foe: first.After, facing: Facing.North, enemyCell: "E3");
            var bypass = Play(game, PlayCard(game.State.Current, 8, "foe")).Effects.Single();
            Assert.That(bypass.BypassShield, Is.True);
            Assert.That((bypass.After.Hp, bypass.After.Shield, bypass.ShieldAbsorbed), Is.EqualTo((60, 30, 0)));
        }

        [Test]
        public void RemainingShieldPersistsThroughTwoConsecutiveEnemyTurnsUntilTheNextHit()
        {
            var game = Encounter(foe: Vitals.Full(100).GrantShield(50));
            Play(game, PlayCard(game.State.Current, 5, "foe"));
            Play(game, PlayCard(game.State.Current, 2, "hero"));
            foreach (int time in new[] { 0, 4 })
            {
                var enemy = game.State.Active;
                Assert.That(enemy.Id, Is.EqualTo("foe"));
                Assert.That((enemy.Vitals.Hp, enemy.Vitals.Shield), Is.EqualTo((100, 30)));
                Assert.That(game.State.Now, Is.EqualTo(new BattleTime(time)));
                Play(game, EnemyCard(game.State.Current, "bolt", "hero"));
                Play(game, EndTurn(game.State.Current));
            }
            var hit = Play(game, PlayCard(game.State.Current, 1, "foe")).Effects.Single();
            Assert.That((hit.After.Hp, hit.After.Shield, hit.ShieldAbsorbed), Is.EqualTo((90, 0, 30)));
        }

        [Test]
        public void CopiesOfTheSameCardUseTheirOwnLevelAndTheActorsSpeed()
        {
            var game = Encounter(level: 2, speed: 125, foe: Vitals.Full(120));
            var first = Play(game, PlayCard(game.State.Current, 1, "foe"));
            var second = Play(game, PlayCard(game.State.Current, 6, "foe"));
            Assert.That(first.Effects.Single().Card, Is.SameAs(second.Effects.Single().Card));
            Assert.That(first.TimeCost, Is.EqualTo(new BattleTime(12, 5)));
            Assert.That(second.TimeCost, Is.EqualTo(new BattleTime(16, 5)));
            Assert.That(first.Effects.Single().HpDamage, Is.EqualTo(60));
            Assert.That(second.Effects.Single().HpDamage, Is.EqualTo(40));
            Assert.That(second.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(28, 5)));
        }

        [TestCase(100, 100, 50, 30, 40, 50, 20)]
        [TestCase(100, 20, 50, 30, 40, 50, 20)]
        [TestCase(100, 20, 100, 30, 40, 70, 0)]
        [TestCase(100, 20, 0, 0, 40, 0, 40)]
        [TestCase(100, 100, 50, 50, 40, 50, 40)]
        [TestCase(101, 100, 50, 0, 50, 50, 0)]
        [TestCase(int.MaxValue, 1, 100, 40, int.MaxValue, int.MaxValue, 40)]
        public void ShieldCommandTraceUsesRecipientCapacityEvenWhenEntirelyWasted(int max, int hp, int percent,
            int initial, int amount, int expected, int wasted)
        {
            var ally = Vitals.Full(max, percent).TakeDamage(max - hp).GrantShield(initial);
            var game = Encounter(ally: ally, shieldAmount: amount);
            Trace(game.State, "Start");
            var shield = Play(game, PlayCard(game.State.Current, 2, "ally"), true).Effects.Single();
            Assert.That(shield.Side, Is.Null);
            Assert.That(shield.ConditionMet, Is.False);
            Assert.That(shield.FacingAfter, Is.EqualTo(Facing.West));
            Assert.That((shield.After.Hp, shield.After.Shield), Is.EqualTo((hp, expected)));
            Assert.That(shield.ShieldGained, Is.EqualTo(expected - initial));
            Assert.That(shield.WastedShield, Is.EqualTo(wasted));
            Assert.That((shield.HpDamage, shield.ShieldAbsorbed, shield.ExcessDamage), Is.EqualTo((0, 0, 0)));
            Assert.That(shield.After.ShieldLimit, Is.EqualTo(ally.ShieldLimit));
            Assert.That(game.State.Active.Vitals.ShieldLimit, Is.EqualTo(50));
            Assert.That(game.State.Performance.PlayerCardPlays, Is.EqualTo(1));
            Assert.That(game.State.ActionsRemaining, Is.EqualTo(1));
            Assert.That(game.State.Heroes["hero"].Graveyard.Single().InstanceId, Is.EqualTo(2));
        }

        [Test]
        public void SelfShieldStacksAcrossActionsThenAbsorbsTheEnemyHit()
        {
            var game = Encounter();
            var a = Play(game, PlayCard(game.State.Current, 2, "hero")).Effects.Single();
            Assert.That((a.ShieldGained, a.WastedShield), Is.EqualTo((40, 0)));
            var b = Play(game, PlayCard(game.State.Current, 7, "hero")).Effects.Single();
            Assert.That((b.ShieldGained, b.WastedShield), Is.EqualTo((10, 30)));
            var hands = game.State.Heroes;
            var hit = Play(game, EnemyCard(game.State.Current, "hit", "hero")).Effects.Single();
            Assert.That((hit.After.Hp, hit.After.Shield, hit.ShieldAbsorbed), Is.EqualTo((100, 40, 10)));
            Assert.That(hit.Instance, Is.Null);
            Assert.That(game.State.Heroes, Is.SameAs(hands));
            Assert.That(game.State.Performance.PlayerCardPlays, Is.EqualTo(2));
        }

        [TestCase(3, Facing.South, 40, 30, 0, false)]
        [TestCase(3, Facing.North, 40, 0, 0, true)]
        [TestCase(4, Facing.North, 40, 5, 20, true)]
        [TestCase(4, Facing.North, 100, 65, 20, true)]
        [TestCase(4, Facing.South, 100, 85, 0, false)]
        public void DirectionalCommandTraceMatchesDecision31(int id, Facing facing, int hp, int left, int shield,
            bool condition)
        {
            var game = Encounter(foe: Vitals.Full(hp).GrantShield(20), facing: facing);
            Trace(game.State, "Start");
            var effect = Play(game, PlayCard(game.State.Current, id, "foe"), true).Effects.Single();
            Assert.That(effect.Side, Is.EqualTo(condition ? AttackSide.Rear : AttackSide.Front));
            Assert.That(effect.ConditionMet, Is.EqualTo(condition));
            Assert.That(effect.BypassShield, Is.EqualTo(condition && id == 4));
            Assert.That(effect.BaseAmount, Is.EqualTo(id == 3 ? 30 : 35));
            Assert.That(effect.Amount, Is.EqualTo(id == 3 && condition ? 60 : effect.BaseAmount));
            Assert.That((effect.After.Hp, effect.After.Shield), Is.EqualTo((left, shield)));
            Assert.That(game.State.Setup.Find("hero").Facing, Is.EqualTo(Facing.North));
            Assert.That(game.State.PendingFacing, Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FacingOverridesApplyOnlyOnCommitAndTheNextHitUsesTheNewDirection(bool custom)
        {
            var game = Encounter(ally: Vitals.Full(100), overrideFacing: custom);
            var start = game.State;
            var attack = PlayCard(start.Current, 1, "foe");
            Assert.That(game.Select(attack).SuggestedFacing, Is.EqualTo(custom ? Facing.West : Facing.North));
            game.Cancel();
            Assert.That(start.Active.Facing, Is.EqualTo(Facing.West));
            Play(game, attack);
            var shieldGame = new Battle(start);
            Play(shieldGame, Move(start.Current, 1, At("D7")));
            Play(shieldGame, ConfirmFacing(shieldGame.State.Current, Facing.West));
            Play(shieldGame, PlayCard(shieldGame.State.Current, 2, "ally"));
            Assert.That(shieldGame.State.Setup.Find("hero").Facing, Is.EqualTo(custom ? Facing.North : Facing.West));
            Play(game, EndTurn(game.State.Current));
            var hit = Play(game, EnemyCard(game.State.Current, "hit", "hero")).Effects.Single();
            Assert.That(hit.Side, Is.EqualTo(custom ? AttackSide.Flank : AttackSide.Front));
        }

        [TestCase(Facing.North, AttackSide.Front)]
        [TestCase(Facing.South, AttackSide.Rear)]
        public void SubsequentAttackUsesConfirmedMovementFacing(Facing facing, AttackSide expected)
        {
            var game = Encounter(enemyCell: "E4");
            Play(game, Move(game.State.Current, 1, At("E5")));
            Play(game, ConfirmFacing(game.State.Current, facing));
            Play(game, EndTurn(game.State.Current));
            Assert.That(Play(game, EnemyCard(game.State.Current, "hit", "hero")).Effects.Single().Side,
                Is.EqualTo(expected));
        }
    }
}
