using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.App;

namespace Game.Adapters
{
    // One version-checked content set shared by Editor, build validation and Player.
    public sealed class BattleContent
    {
        private static readonly string[] SampleTeam = { "aldric", "lyra", "thorgar" };
        private readonly Rules.BattleCatalog catalog;
        private readonly Rules.StarterTeam starter;
        private readonly Rules.TutorialConfig tutorial;
        public CampaignContent Campaign { get; }
        public int CatalogVersion { get; }
        public int TutorialVersion => tutorial.Version;

        public static BattleContent Parse(byte[] campaign, byte[] catalog, byte[] tutorial) =>
            new(CampaignContent.Parse(campaign), catalog, tutorial);

        private BattleContent(CampaignContent campaign, byte[] catalogBytes, byte[] tutorialBytes)
        {
            Campaign = campaign;
            var data = ContentJson.Read(catalogBytes, "Battle-Catalog.json", root =>
            {
                var parsed = BattleJson.Read(root);
                return (parsed.Catalog, parsed.Team, Version: (int)root["version"]);
            });
            (catalog, starter, CatalogVersion) = data;
            tutorial = ContentJson.Read(tutorialBytes, "Tutorial-Opening.json", BattleJson.ReadTutorial);
            if (tutorial.Version != 1 || tutorial.MissionId != "m1")
                throw new InvalidDataException($"Unsupported tutorial version {tutorial.Version} or mission '{tutorial.MissionId}'.");
            CampaignField field;
            try { field = campaign.Field(tutorial.MissionId); }
            catch (KeyNotFoundException error) { throw new InvalidDataException("Missing tutorial mission m1.", error); }
            if (field.LayoutId != "narvan_m1" || field.Objective != MissionObjective.EliminateEnemies ||
                field.Starts.Count != starter.Decks.Count)
                throw new InvalidDataException("Incompatible m1 layout, objective or team size.");
            foreach (string id in SampleTeam) Unit(id, Team.Player);
            foreach (var enemy in field.Initial) Unit(enemy.Unit, Team.Enemy);
            // These are recommendations. P16 skips absent copies, blocked cells and unavailable targets.
            foreach (var candidate in tutorial.Candidates)
            {
                if (candidate.HeroId != null) Unit(candidate.HeroId, Team.Player);
                foreach (string id in new[] { candidate.MoveCardId, candidate.AttackCardId })
                    if (!catalog.Cards.TryGetValue(id, out var card) || card.Access == Rules.CardAccess.Enemy)
                        throw new InvalidDataException($"Unknown tutorial player card '{id}'.");
                if (!field.Initial.Any(e => e.Id == candidate.TargetId))
                    throw new InvalidDataException($"Unknown tutorial target '{candidate.TargetId}' in '{field.Id}'.");
            }
        }

        private Rules.UnitDefinition Unit(string id, Team team) =>
            catalog.Units.TryGetValue(id, out var unit) && unit.Team == (Rules.Team)team ? unit :
                throw new InvalidDataException($"Missing {team} definition '{id}'.");

        public ConfirmedBattle SampleM1(string battleId, ulong seed, bool firstConfirmedM1Start)
        {
            var field = Campaign.Field("m1");
            var decks = starter.Decks.ToDictionary(d => d.HeroId);
            var heroes = SampleTeam.Select((id, i) =>
                new SavedHero(id, id, field.Starts[i], (Facing)catalog.Units[id].Facing,
                    decks[id].Cards.Select(c => c.CopyId)));
            return BindConfirmed(battleId, field.Id, "lyra", heroes,
                starter.Inventory.Select(c => new OwnedCard(c.CopyId, c.BaseId, c.Level)), seed, firstConfirmedM1Start);
        }

        public ConfirmedBattle BindConfirmed(string battleId, string missionId, string leaderId,
            IEnumerable<SavedHero> teamOrder, IEnumerable<OwnedCard> inventory, ulong seed,
            bool firstConfirmedM1Start, BattleSettings settings = null)
        {
            var field = Campaign.Field(missionId);
            if (field.Objective != MissionObjective.EliminateEnemies)
                throw new NotSupportedException($"Unsupported battle objective for '{missionId}'.");
            var heroes = teamOrder.ToArray();
            var players = heroes.ToDictionary(h => h.Position);
            if (players.Count != field.Starts.Count || !field.Starts.All(players.ContainsKey))
                throw new ArgumentException($"Deployment must match the starting cells for '{missionId}'.");

            CombatantStart Deploy(string id, string definition, Team team, CellPosition cell, Facing? facing = null)
            {
                var unit = Unit(definition, team);
                var stats = unit.Vitals;
                return new CombatantStart(id, team, cell, facing ?? (Facing)unit.Facing,
                    stats.MaxHp, stats.Hp, stats.Shield, stats.ShieldLimit, definition);
            }

            // Field order is independent of the order in which the caller supplied the saved decks.
            var roster = field.Starts.Select(cell => players[cell])
                .Select(h => Deploy(h.Id, h.DefinitionId, Team.Player, h.Position, h.Facing))
                .Concat(field.Initial.Select(e => Deploy(e.Id, e.Unit, Team.Enemy, e.Position)));
            var deployment = new BattlefieldDefinition(field.Id, field.LayoutId, Campaign.Version,
                field.Columns, field.Rows, field.Terrain, roster.ToArray());
            return new ConfirmedBattle(battleId, leaderId, deployment, heroes, inventory, seed,
                firstConfirmedM1Start, settings, CatalogVersion, catalog, missionId == tutorial.MissionId ? tutorial : null);
        }
    }
}
