using System;
using System.Collections.Generic;
using System.Linq;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    internal static class CombatFixture
    {
        // With a full eight-card hand, slots 1..8 are always selectable regardless of shuffle order.
        internal static Battle Encounter(Vitals hero = null, Vitals foe = null, Vitals ally = null, Vitals other = null,
            Facing facing = Facing.South, string enemyCell = "E5", string secondCell = "F6",
            string leader = null, TargetingRules targeting = null, Battlefield field = null,
            int level = 1, int speed = 100, int shieldAmount = 40, int shieldMin = 0, bool overrideFacing = false)
        {
            var player = new UnitDefinition("knight", Team.Player, Facing.West, 100, speed);
            var friend = new UnitDefinition("ranger", Team.Player, Facing.North, 100);
            var enemy = new UnitDefinition("bandit", Team.Enemy, Facing.South, 100,
                fixedCards: new[] { "step", "hit", "bolt", "ward" }, basicMoveId: "step");
            var rear = new DirectionalEffect(AttackSide.Rear, bypassShield: true);
            var cards = new[]
            {
                new CardDefinition("cut", CardAccess.Universal, null, CardRarity.Common, CardEffect.Melee, 1, 1, true,
                    new[] { new CardLevel(4, 40), new CardLevel(3, 60) },
                    facingAfterUse: overrideFacing ? FacingBehavior.Preserve : null),
                new CardDefinition("guard", CardAccess.Universal, null, CardRarity.Common, CardEffect.Shield,
                    shieldMin, 2, true, new[] { new CardLevel(4, shieldAmount) },
                    facingAfterUse: overrideFacing ? FacingBehavior.FaceTarget : null),
                new CardDefinition("dagger", CardAccess.Universal, null, CardRarity.Common, CardEffect.Melee, 1, 1, true,
                    new[] { new CardLevel(5, 30, new DirectionalEffect(AttackSide.Rear, 60)) }),
                new CardDefinition("arrow", CardAccess.Universal, null, CardRarity.Common, CardEffect.Ranged, 1, 5, true,
                    new[] { new CardLevel(5, 35, rear) }),
                new CardDefinition("jab", CardAccess.Universal, null, CardRarity.Common, CardEffect.Melee, 1, 1, true,
                    new[] { new CardLevel(3, 20) }),
                new CardDefinition("pierce", CardAccess.Universal, null, CardRarity.Common, CardEffect.Ranged, 2, 5, true,
                    new[] { new CardLevel(5, 40, rear) }),
                new CardDefinition("step", CardAccess.Enemy, null, null, CardEffect.Move, 0, 0, false,
                    new[] { new CardLevel(20, 0) }),
                new CardDefinition("hit", CardAccess.Enemy, null, null, CardEffect.Melee, 1, 1, true,
                    new[] { new CardLevel(5, 10) }),
                new CardDefinition("bolt", CardAccess.Enemy, null, null, CardEffect.Ranged, 1, 6, true,
                    new[] { new CardLevel(4, 40) }),
                new CardDefinition("ward", CardAccess.Enemy, null, null, CardEffect.Shield, 0, 2, true,
                    new[] { new CardLevel(4, 40) }),
                new CardDefinition("unlisted", CardAccess.Enemy, null, null, CardEffect.Melee, 1, 1, true,
                    new[] { new CardLevel(1, 99) })
            };
            var slots = new[] { "cut", "guard", "dagger", "arrow", "jab", "cut", "guard", "pierce" };
            var catalog = new BattleCatalog(cards, new[] { player, friend, enemy }, deckSize: slots.Length);
            HeroDeck Deck(string id) => new(id, slots.Select((c, i) => new CardCopy(id + i, c, i == 0 ? level : 1)));
            var decks = new List<HeroDeck> { Deck(player.Id) };
            var units = new List<Combatant>
            {
                new("hero", Team.Player, At("E6"), player.Facing, hero ?? player.Vitals, player.Id),
                new("foe", Team.Enemy, At(enemyCell), facing, foe ?? enemy.Vitals, enemy.Id)
            };
            if (ally != null)
            {
                units.Add(new Combatant("ally", Team.Player, At("D6"), friend.Facing, ally, friend.Id));
                decks.Add(Deck(friend.Id));
            }
            if (other != null)
                units.Add(new Combatant("other", Team.Enemy, At(secondCell), Facing.East, other, enemy.Id));
            var setup = new BattleSetup(field ?? new Battlefield(10, 10, Array.Empty<Cell>(), Array.Empty<Cell>()), units);
            return new Battle(new BattleState("test", setup, catalog, decks, decks.SelectMany(d => d.Cards),
                BattleRandom.FromSeed(42).Capture(), handSize: slots.Length, targeting: targeting, leaderId: leader));
        }
    }
}
