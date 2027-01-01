using System;

namespace Game.Rules
{
    // Both preview and resolution use the returned value. Preview never changes the target.
    public sealed class Vitals
    {
        public int MaxHp { get; }
        public int Hp { get; }
        public int Shield { get; }
        public int ShieldLimit { get; }
        public bool IsAlive => Hp > 0;

        public Vitals(int maxHp, int hp, int shield, int shieldLimit)
        {
            if (maxHp <= 0) throw new ArgumentOutOfRangeException(nameof(maxHp));
            if (hp < 0 || hp > maxHp) throw new ArgumentOutOfRangeException(nameof(hp));
            if (shieldLimit < 0) throw new ArgumentOutOfRangeException(nameof(shieldLimit));
            if (shield < 0 || shield > shieldLimit) throw new ArgumentOutOfRangeException(nameof(shield));
            MaxHp = maxHp;
            Hp = hp;
            Shield = shield;
            ShieldLimit = shieldLimit;
        }

        public static Vitals Full(int maxHp, int shieldPercent = 50)
        {
            if (maxHp <= 0) throw new ArgumentOutOfRangeException(nameof(maxHp));
            if (shieldPercent < 0) throw new ArgumentOutOfRangeException(nameof(shieldPercent));
            // Round down once, using max HP even when the target is wounded later.
            int limit = checked((int)((long)maxHp * shieldPercent / 100));
            return new Vitals(maxHp, maxHp, 0, limit);
        }

        public Vitals GrantShield(int amount)
        {
            if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            if (!IsAlive) return this;
            int added = Math.Min(amount, ShieldLimit - Shield);
            return new Vitals(MaxHp, Hp, Shield + added, ShieldLimit);
        }

        public Vitals TakeDamage(int damage, bool bypassShield = false)
        {
            if (damage < 0) throw new ArgumentOutOfRangeException(nameof(damage));
            if (!IsAlive) return this;
            int absorbed = bypassShield ? 0 : Math.Min(Shield, damage);
            return new Vitals(MaxHp, Math.Max(0, Hp - (damage - absorbed)), Shield - absorbed, ShieldLimit);
        }
    }
}
