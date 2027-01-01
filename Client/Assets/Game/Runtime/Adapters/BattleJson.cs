using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.Rules;
using Newtonsoft.Json.Linq;

[assembly: InternalsVisibleTo("Game.Rules.Tests")]

namespace Game.Adapters
{
    internal static class BattleJson
    {
        public static TutorialConfig ReadTutorial(JObject root)
        {
            OnlyFields(root, "missionId", "version", "candidates");
            TutorialCandidate Candidate(JToken item)
            {
                OnlyFields(item, "id", "heroId", "moveCardId", "attackCardId", "destination", "targetId");
                string cell = Text(item, "destination");
                // A well-formed label outside this particular battlefield is a gameplay rejection.
                if (cell.Contains('\0') || cell.Length < 2 || cell[0] < 'A' || cell[0] > 'Z' || cell[1] == '0' ||
                    !int.TryParse(cell.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int row))
                    throw new ArgumentException($"Invalid destination '{cell}'.");
                return new TutorialCandidate(Text(item, "id"), Text(item, "moveCardId"), Text(item, "attackCardId"),
                    new Cell(cell[0] - 'A', row - 1), Text(item, "targetId"),
                    item["heroId"] == null ? null : Text(item, "heroId"));
            }
            return new TutorialConfig(Text(root, "missionId"), Number(root, "version"),
                Required(root, "candidates", JTokenType.Array).Select(Candidate));
        }

        public static (BattleCatalog Catalog, StarterTeam Team) Read(JObject root)
        {
            OnlyFields(root, "version", "provisional", "deckSize", "copyLimit", "sharedUniversalId",
                "heroes", "enemies", "cards", "inventory");
            if (Number(root, "version") != 1 || !Flag(root, "provisional"))
                throw new ArgumentException("Expected provisional battle catalog version 1.");

            var heroes = Items(root, "heroes");
            var units = heroes.Select(h => Unit(h, Team.Player))
                .Concat(Items(root, "enemies").Select(e => Unit(e, Team.Enemy)));
            var catalog = new BattleCatalog(Items(root, "cards").Select(Card), units,
                Number(root, "deckSize"), Number(root, "copyLimit"));

            var inventory = ((JObject)Required(root, "inventory", JTokenType.Object)).Properties()
                .ToDictionary(p => p.Name, p =>
                {
                    OnlyFields(p.Value, "baseId", "level");
                    return new CardCopy(p.Name, Text(p.Value, "baseId"), Number(p.Value, "level"));
                });
            CardCopy Resolve(string id) => inventory.TryGetValue(id, out var copy)
                ? copy : throw new ArgumentException($"Missing inventory copy '{id}'.");
            var decks = heroes.Select(h => new HeroDeck(Text(h, "id"), Ids(h, "starterDeck").Select(Resolve)));
            return (catalog, new StarterTeam(catalog, Text(root, "sharedUniversalId"), decks, inventory.Values));
        }

        private static UnitDefinition Unit(JToken unit, Team team)
        {
            if (team == Team.Player)
                OnlyFields(unit, "id", "hp", "facing", "speed", "movementRange", "shieldPercent",
                    "tags", "starterDeck", "publicAttacks");
            else
                OnlyFields(unit, "id", "hp", "facing", "speed", "movementRange", "shieldPercent",
                    "fixedCards", "basicMoveId", "scoringRole", "keyCards");
            return new UnitDefinition(Text(unit, "id"), team, Name<Facing>(unit, "facing"),
                Number(unit, "hp"), Number(unit, "speed"), Number(unit, "movementRange"), Number(unit, "shieldPercent"),
                team == Team.Player ? Ids(unit, "tags") : null,
                team == Team.Enemy ? Ids(unit, "fixedCards") : null,
                team == Team.Enemy ? Text(unit, "basicMoveId") : null,
                unit["publicAttacks"] == null ? null : Items(unit, "publicAttacks").Select(PublicAttack),
                unit["scoringRole"] == null ? null : new EnemyScoringRules(Name<ScoringRole>(unit, "scoringRole")),
                unit["keyCards"] == null ? null : Ids(unit, "keyCards"));
        }

        private static PublicAttackProfile PublicAttack(JToken attack)
        {
            if (attack is JObject profile && profile["meleePattern"] != null)
            {
                OnlyFields(attack, "meleePattern");
                return new PublicAttackProfile(Name<MeleePattern>(attack, "meleePattern"));
            }
            OnlyFields(attack, "minRange", "maxRange", "requiresLineOfSight", "rangeMetric");
            return new PublicAttackProfile(Number(attack, "minRange"), Number(attack, "maxRange"),
                Flag(attack, "requiresLineOfSight"),
                attack["rangeMetric"] == null ? null : Name<RangeMetric>(attack, "rangeMetric"));
        }

        private static CardDefinition Card(JToken card)
        {
            OnlyFields(card, "id", "access", "requirement", "rarity", "effect", "minRange", "maxRange",
                "requiresLineOfSight", "levels", "cooldown", "copyLimit", "afterUse",
                "meleePattern", "rangeMetric", "facingAfterUse");
            var access = Name<CardAccess>(card, "access");
            return new CardDefinition(Text(card, "id"), access,
                card["requirement"] == null ? null : Text(card, "requirement"),
                card["rarity"] == null ? (CardRarity?)null : Name<CardRarity>(card, "rarity"),
                Name<CardEffect>(card, "effect"), card["minRange"] == null ? null : Number(card, "minRange"),
                Number(card, "maxRange"),
                Flag(card, "requiresLineOfSight"),
                Items(card, "levels").Select(Level),
                access == CardAccess.Enemy || card["cooldown"] != null ? Number(card, "cooldown") : 0,
                card["copyLimit"] == null ? (int?)null : Number(card, "copyLimit"),
                card["afterUse"] == null ? CardDisposition.Graveyard : Name<CardDisposition>(card, "afterUse"),
                card["meleePattern"] == null ? null : Name<MeleePattern>(card, "meleePattern"),
                card["rangeMetric"] == null ? null : Name<RangeMetric>(card, "rangeMetric"),
                card["facingAfterUse"] == null ? null : Name<FacingBehavior>(card, "facingAfterUse"));
        }

        private static CardLevel Level(JToken level)
        {
            // Version 1 upgrades can only tune the shared effect, never introduce another one.
            OnlyFields(level, "timeCost", "amount", "directional");
            DirectionalEffect condition = null;
            var data = level["directional"];
            if (data != null)
            {
                OnlyFields(data, "side", "amount", "bypassShield");
                condition = new DirectionalEffect(Name<AttackSide>(data, "side"),
                    data["amount"] == null ? null : Number(data, "amount"),
                    data["bypassShield"] != null && Flag(data, "bypassShield"));
            }
            return new CardLevel(Number(level, "timeCost"), Number(level, "amount"), condition);
        }

        private static void OnlyFields(JToken token, params string[] names)
        {
            if (!(token is JObject obj)) throw new ArgumentException($"Expected an object at '{token.Path}'.");
            foreach (var field in obj.Properties())
                if (!names.Contains(field.Name)) throw new ArgumentException($"Unknown field '{field.Path}'.");
        }

        private static JToken Required(JToken parent, string key, JTokenType type) =>
            parent is JObject obj && obj[key]?.Type == type ? obj[key]
                : throw new ArgumentException($"Missing or invalid {type} at '{parent.Path}.{key}'.");

        private static string Text(JToken parent, string key) => (string)Required(parent, key, JTokenType.String);
        private static int Number(JToken parent, string key) => (int)Required(parent, key, JTokenType.Integer);
        private static bool Flag(JToken parent, string key) => (bool)Required(parent, key, JTokenType.Boolean);

        private static T Name<T>(JToken parent, string key) where T : struct, Enum
        {
            string text = Text(parent, key);
            return Enum.TryParse<T>(text, out var value) && Enum.GetName(typeof(T), value) == text
                ? value : throw new ArgumentException($"Unknown {key} '{text}' at '{parent.Path}'.");
        }

        private static JArray Items(JToken parent, string key)
        {
            var items = (JArray)Required(parent, key, JTokenType.Array);
            return items.Count > 0 ? items : throw new ArgumentException($"Empty '{items.Path}'.");
        }

        private static IEnumerable<string> Ids(JToken parent, string key) => Items(parent, key).Select(t =>
            t.Type == JTokenType.String ? (string)t : throw new ArgumentException($"Invalid ID at '{t.Path}'."));
    }
}
