using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.App;

[assembly: InternalsVisibleTo("Game.App.Tests")]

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

        public DeploymentPlan PrepareDeployment(string missionId)
        {
            var field = Campaign.Field(missionId);
            if (field.Starts.Count != SampleTeam.Length)
                throw new InvalidDataException($"Incompatible team size for '{missionId}'.");
            var decks = starter.Decks.ToDictionary(d => d.HeroId);
            var heroes = SampleTeam.Select((id, i) =>
                new SavedHero(id, id, field.Starts[i], (Facing)catalog.Units[id].Facing,
                    decks[id].Cards.Select(c => c.CopyId)));
            var enemies = field.Initial.Select(e => new EnemyInspection(e.Id, e.Role, e.Position, Unit(e.Unit, Team.Enemy)));
            var inspection = new DeploymentInspection(field.Columns, field.Rows, field.Terrain, field.Starts,
                enemies, field.RevealedWaves);
            return new DeploymentPlan(field.Id, field.FixedDeployment, inspection, "lyra", heroes);
        }

        internal IEnumerable<OwnedCard> StarterInventory =>
            starter.Inventory.Select(c => new OwnedCard(c.CopyId, c.BaseId, c.Level));

        internal BattlefieldView ValidateStart(BattleStartRequest request, IEnumerable<OwnedCard> inventory,
            BattleSettings settings)
        {
            // The local account uses the catalog hero IDs and initial facings. Neither is editable in deployment.
            foreach (var hero in request.TeamOrder)
                if (hero == null || hero.Id != hero.DefinitionId ||
                    hero.Facing != (Facing)Unit(hero.DefinitionId, Team.Player).Facing)
                    throw new ArgumentException("Unexpected hero identity or facing.");
            if (settings.HandSize < 1 || settings.HandSize > catalog.DeckSize)
                throw new ArgumentException("Invalid hand size.");
            var (decks, copies) = ConfirmedBattle.ResolveTeam(request, inventory);
            catalog.ValidateActiveTeam(decks, copies);
            return BuildDeployment(request);
        }

        internal BattlefieldView BuildDeployment(BattleStartRequest request)
        {
            string missionId = request.MissionId;
            var field = Campaign.Field(missionId);
            if (field.Objective != MissionObjective.EliminateEnemies)
                throw new NotSupportedException($"Unsupported battle objective for '{missionId}'.");
            var heroes = request.TeamOrder;
            if (heroes.Count != SampleTeam.Length || heroes.Any(h => h == null) ||
                !heroes.Any(h => h.Id == request.LeaderId))
                throw new ArgumentException("Expected a complete team and a deployed leader.");
            var players = heroes.ToDictionary(h => h.Position);
            if (players.Count != field.Starts.Count || !field.Starts.All(players.ContainsKey))
                throw new ArgumentException($"Deployment must match the starting cells for '{missionId}'.");
            foreach (var hero in heroes)
            {
                int slot = Array.IndexOf(SampleTeam, hero.DefinitionId);
                if (slot < 0 || (field.FixedDeployment && !hero.Position.Equals(field.Starts[slot])))
                    throw new ArgumentException($"Invalid placement for '{hero.Id}'.");
            }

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
            return BattlefieldReader.Convert(new BattlefieldDefinition(field.Id, field.LayoutId, Campaign.Version,
                field.Columns, field.Rows, field.Terrain, roster.ToArray()));
        }

        internal ConfirmedBattle BindConfirmed(string battleId, BattleStartRequest request, DateTimeOffset started,
            BattlefieldView field, IEnumerable<OwnedCard> inventory, ulong seed, bool firstM1, BattleSettings settings)
        {
            var mission = Campaign.Field(field.Id);
            return new ConfirmedBattle(battleId, request, started, field, inventory, seed, firstM1, settings,
                CatalogVersion, catalog, field.Id == tutorial.MissionId ? tutorial : null,
                mission.Objective.ToString(), mission.Difficulty.ToString(), mission.FixedDeployment);
        }
    }
}
