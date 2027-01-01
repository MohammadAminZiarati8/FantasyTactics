using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    internal static class EnemyFixture
    {
        // A1 to D1 admits both the repeatable shot and the cost-8, cooldown-15 heavy arrow.
        internal static Battle Bow(string hero = "D1", bool secondHero = false, Battlefield field = null,
            TurnRules rules = null, MovementRules movement = null, Action<JObject> configure = null,
            string secondBow = null, TargetingRules targeting = null)
        {
            var json = CatalogFixture.Json();
            configure?.Invoke(json);
            var (catalog, team) = CatalogFixture.Read(json);
            Combatant Spawn(string id, string type, string cell)
            {
                var unit = catalog.Units[type];
                return new Combatant(id, unit.Team, At(cell), unit.Facing, unit.Vitals, type);
            }

            var units = new List<Combatant> { Spawn("archer", "bow", "A1") };
            if (secondBow != null) units.Add(Spawn("other", "bow", secondBow));
            if (secondHero) units.Add(Spawn("lyra", "lyra", "D2"));
            units.Add(Spawn("aldric", "aldric", hero));
            var board = field ?? new Battlefield(7, 3, Array.Empty<Cell>(), Array.Empty<Cell>());
            var game = new Battle(new BattleState("arrows", new BattleSetup(board, units), catalog,
                team.Decks.Take(secondHero ? 2 : 1).ToArray(), team.Inventory, BattleRandom.FromSeed(42).Capture(),
                rules ?? new TurnRules(waitingCost: 40), movement, targeting: targeting));
            BattleFixture.Play(game, BattleCommand.Wait(game.State.Current));
            return game;
        }
    }
}
