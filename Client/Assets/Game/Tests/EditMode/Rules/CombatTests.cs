using System;
using NUnit.Framework;

namespace Game.Rules.Tests
{
    [Category("Combat")]
    public sealed class CombatTests
    {
        [Test]
        public void DamagePreviewDoesNotMutateTargetOrSpendShieldTwice()
        {
            var before = Vitals.Full(100).GrantShield(50);
            var preview = before.TakeDamage(20);
            Assert.That(before.Shield, Is.EqualTo(50));
            Assert.That(preview.Hp, Is.EqualTo(100));
            Assert.That(preview.Shield, Is.EqualTo(30));
            var hit = preview.TakeDamage(40);
            Assert.That(hit.Hp, Is.EqualTo(90));
            Assert.That(hit.Shield, Is.Zero);
            var piercing = preview.TakeDamage(40, bypassShield:true);
            Assert.That(piercing.Hp, Is.EqualTo(60));
            Assert.That(piercing.Shield, Is.EqualTo(30));
        }

        [TestCase(100, 50, 50)]
        [TestCase(20, 50, 50)]
        [TestCase(20, 100, 70)]
        public void ShieldUsesMaxHpAndPerUnitCap(int current, int limitPercent, int expected)
        {
            var target = Vitals.Full(100, limitPercent).TakeDamage(100-current);
            Assert.That(target.GrantShield(30).GrantShield(40).Shield, Is.EqualTo(expected));
        }

        [Test]
        public void LethalDamageAndOverflowHaveDefinedBoundaries()
        {
            var hp = Vitals.Full(101).GrantShield(int.MaxValue);
            Assert.That(hp.Shield, Is.EqualTo(50));
            var defeated = hp.TakeDamage(int.MaxValue);
            Assert.That(defeated.Hp, Is.Zero);
            Assert.That(defeated.IsAlive, Is.False);
            Assert.That(defeated.GrantShield(20).Shield, Is.Zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => hp.TakeDamage(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => hp.GrantShield(-1));
        }
    }
}
