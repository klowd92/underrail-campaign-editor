using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Microsoft.Xna.Framework;

namespace Underrail.Campaign.Core
{
    /// <summary>A mistake in a campaign description: where (a JSON path such as zones[2].exits[0]) and what.</summary>
    public sealed class BuildException : Exception
    {
        public BuildException(string where, string message) : base($"{where}: {message}") { }
    }

    /// <summary>
    /// Builds a campaign from one JSON description (AGENT-GUIDE.md has the format): quests, stores, NPCs, dialogs, zones (new
    /// or edits of existing ones) with floors, walls, objects, NPCs, waypoints, exits and triggers, and their locales. Each run
    /// rebuilds what the description names (new zones get new ids each time); files it doesn't name are left alone. It ends
    /// with the package check. Everything goes through the same code as the editors.
    /// </summary>
    public sealed class CampaignBuilder
    {
        private readonly GameRuntime _game;
        private readonly string _campaign;
        private readonly List<string> _requires;
        private readonly Action<string> _log;
        private readonly Blueprints _blueprints;
        private readonly Items _items;
        private readonly Characters _characters;
        private readonly DialogLogic _logic;
        private readonly TriggerLogic _jobs;
        private readonly Dictionary<string, Dictionary<string, object>> _npcSpecs = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);

        public CampaignBuilder(GameRuntime game, string campaignFolder, IEnumerable<string> requires, Action<string> log)
        {
            _game = game;
            _campaign = Path.GetFullPath(campaignFolder).TrimEnd('\\');
            _requires = (requires ?? Enumerable.Empty<string>()).Select(r => Path.GetFullPath(r).TrimEnd('\\')).ToList();
            _log = log ?? (s => { });
            _blueprints = new Blueprints(game);
            _items = new Items(game);
            _characters = new Characters(game);
            _logic = new DialogLogic(game);
            _jobs = new TriggerLogic(game);
        }

        public string CampaignName => Path.GetFileName(_campaign);

        /// <summary>The folder pictures (item icons) are named relative to: the description file's folder.</summary>
        public string BaseFolder { get; set; }

        /// <summary>Reads a description file (JSON). Its "requires" list adds campaigns this one is built on.</summary>
        public static Dictionary<string, object> Load(string file)
        {
            string text;
            try { text = File.ReadAllText(file); }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            { throw new BuildException("(file)", $"can't read '{file}': {ex.Message}"); }
            try { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(text) as Dictionary<string, object> ?? throw new BuildException("(file)", "the description must be a JSON object { ... }"); }
            catch (ArgumentException ex) { throw new BuildException("(file)", "not valid JSON: " + ex.Message); }
        }

        /// <summary>Builds everything in <paramref name="spec"/>; returns the package check's issues.</summary>
        public List<PackageIssue> Build(Dictionary<string, object> spec)
        {
            Directory.CreateDirectory(Path.Combine(_campaign, "data"));
            Known(spec, "(top)", "campaign", "requires", "icons", "items", "quests", "stores", "npcs", "dialogs", "zones", "notes");
            // The campaign's own items, then those of the campaigns it is built on, come before the game's everywhere.
            Core.Items.UseCampaigns(_game, new[] { _campaign }.Concat(_requires));
            // Named icons first (items, buffs and abilities may name them).
            foreach (var (ic, k) in List(spec, "icons", "(top)").Select((ic, k) => (ic, k)))
            {
                var iw = $"icons[{k}]";
                Known(ic, iw, "name", "picture", "notes");
                var name = Str(ic, "name", iw);
                var picture = Str(ic, "picture", iw);
                var file = Path.IsPathRooted(picture) ? picture : Path.Combine(BaseFolder ?? Directory.GetCurrentDirectory(), picture);
                if (!File.Exists(file)) throw new BuildException(iw + ".picture", $"no picture '{file}'");
                try { CampaignIcons.Add(_game, _campaign, name, file); }
                catch (Exception ex) when (!(ex is BuildException)) { throw new BuildException(iw, ex.Message); }
                _log($"icon {name}");
            }
            // Quests before items: an item's use (and every later dialog and trigger) names them by their name in the game (QuestRef).
            var quests = List(spec, "quests", "(top)");
            if (quests.Count > 0)
            {
                var list = quests.Select((q, i) =>
                {
                    var w = $"quests[{i}]";
                    Known(q, w, "name", "group", "journal", "classicXp", "oddityXp", "notes");
                    return new Quest { Name = Str(q, "name", w), Group = Str(q, "group", w, CampaignName), Journal = Str(q, "journal", w),
                        ClassicXp = Int(q, "classicXp", w, 500), OddityXp = Int(q, "oddityXp", w, 1) };
                }).ToList();
                CampaignQuests.Save(_campaign, list);
                _log($"quests: {list.Count}");
            }
            var items = List(spec, "items", "(top)");
            for (int i = 0; i < items.Count; i++) BuildItem(items[i], $"items[{i}]");
            var stores = List(spec, "stores", "(top)");
            for (int i = 0; i < stores.Count; i++) BuildStore(stores[i], $"stores[{i}]");
            var npcs = List(spec, "npcs", "(top)");
            for (int i = 0; i < npcs.Count; i++) BuildNpc(npcs[i], $"npcs[{i}]");
            var dialogs = List(spec, "dialogs", "(top)");
            for (int i = 0; i < dialogs.Count; i++) BuildDialog(dialogs[i], $"dialogs[{i}]");
            var zones = List(spec, "zones", "(top)");
            var world = new World(_game);
            foreach (var (z, i) in zones.Select((z, i) => (z, i)))
            {
                var w = $"zones[{i}]";
                if (!z.ContainsKey("base"))
                {
                    var name = Str(z, "name", w);
                    world.SaveCampaignLocale(_campaign, Locale(world, z, w, name));
                }
            }
            for (int i = 0; i < zones.Count; i++) BuildZone(zones[i], $"zones[{i}]");
            // mod.json: what UnderRailWorks loads the campaign by (name, version, the campaigns it needs); an author's keys stay.
            CampaignManifest.Ensure(_campaign, _requires, spec.TryGetValue("notes", out var notes) ? notes as string : null);
            var issues = new CampaignPackage(_game, _campaign, _requires).Check();
            return issues;
        }

        /// <summary>A quest named in the description: the campaign's or a required campaign's by its plain name becomes its name in
        /// the game (&lt;mod id lower-cased&gt;.&lt;name&gt;, as UnderRailWorks stores it and the campaign plugin registers it).</summary>
        private string QuestRef(string name) => CampaignQuests.Resolve(new[] { _campaign }.Concat(_requires), name);

        // ================= Items =================

        private static readonly string[] Pictures = { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };

        private void BuildItem(Dictionary<string, object> o, string w)
        {
            Known(o, w, "id", "like", "name", "description", "icon", "level", "value", "weight", "stack", "damage", "actionPoints", "critChance", "critDamage",
                "strength", "range", "optimalRange", "precision", "burstShots", "burstPrecision", "magazine", "energyPerShot", "impactSpeed", "onHit",
                "specialAttack", "spreadAngle", "resistances", "armorPenalty", "effects", "keepEffects", "abilities", "keepAbilities", "use", "loot", "ownAttacks", "notes");
            var id = Id(o, "id", w);
            var like = Item(Str(o, "like", w), w + ".like");
            ItemDefinition item;
            try { item = CampaignItems.Make(_game, _campaign, id, like.Path, Str(o, "name", w)); }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException) { throw new BuildException(w, ex.Message); }
            if (o.ContainsKey("description")) item.Description = Str(o, "description", w);
            if (o.ContainsKey("level")) item.Level = Int(o, "level", w, 0);
            if (o.ContainsKey("value")) item.Value = Num(o, "value", w, 0, 0, 1e7);
            if (o.ContainsKey("weight")) item.Weight = Num(o, "weight", w, 0, 0, 1000);
            if (o.ContainsKey("stack")) item.StackSize = Math.Max(1, Int(o, "stack", w, 1));
            var weaponKeys = new[] { "damage", "actionPoints", "critChance", "critDamage", "range", "optimalRange", "precision", "burstShots", "burstPrecision", "magazine", "energyPerShot", "impactSpeed", "onHit", "specialAttack", "spreadAngle" };
            var forWeapons = weaponKeys.FirstOrDefault(o.ContainsKey);
            if (forWeapons != null && !item.IsWeapon) throw new BuildException($"{w}.{forWeapons}", $"weapon numbers are for weapons; '{like.Path}' is not one (\"like\" a weapon: ctool item weapons\\steelcrowbar shows one)");
            try
            {
                if (o.ContainsKey("damage")) item.Damage = Damage(o["damage"], w + ".damage");
                if (o.ContainsKey("actionPoints")) item.ActionPoints = Int(o, "actionPoints", w, 0);
                if (o.ContainsKey("critChance")) item.CritChance = Num(o, "critChance", w, 0, 0, 1);
                if (o.ContainsKey("critDamage")) item.CritDamage = Num(o, "critDamage", w, 0, 0, 10);
                if (o.ContainsKey("strength"))
                {
                    if (item.IsWeapon) item.Strength = Int(o, "strength", w, 0);
                    else if (item.IsArmor) item.ArmorStrength = Int(o, "strength", w, 0);
                    else throw new BuildException(w + ".strength", $"strength is for weapons and armor; '{like.Path}' is neither");
                }
                if (o.ContainsKey("resistances") || o.ContainsKey("armorPenalty"))
                {
                    if (!item.IsArmor) throw new BuildException(w + (o.ContainsKey("resistances") ? ".resistances" : ".armorPenalty"), $"resistances and armor penalty are for armor (vests, helmets, boots, belts...); '{like.Path}' is not armor");
                    if (o.ContainsKey("resistances")) item.Resistances = List(o, "resistances", w).Select((r, k) =>
                    {
                        var rw = $"{w}.resistances[{k}]";
                        Known(r, rw, "type", "threshold", "percent");
                        return new ItemResistance { Type = Choice(Str(r, "type", rw), ItemDefinition.DamageTypes(_game), rw + ".type"), Threshold = Int(r, "threshold", rw, 0), Percent = Num(r, "percent", rw, 0, 0, 1) };
                    }).ToList();
                    if (o.ContainsKey("armorPenalty")) item.ArmorPenalty = Num(o, "armorPenalty", w, 0, 0, 1);
                }
                if (o.ContainsKey("abilities") || o.ContainsKey("keepAbilities"))
                {
                    if (!item.IsEquippable) throw new BuildException(w + ".abilities", $"abilities are for things that are worn or held; '{like.Path}' is not");
                    if (!Bool(o, "keepAbilities", w, true)) item.ClearAbilities();
                    foreach (var (a, k) in List(o, "abilities", w, raw: true).Select((a, k) => (a, k)))
                    {
                        var name = a as string ?? throw new BuildException($"{w}.abilities[{k}]", "an ability's name (ctool abilities lists them)");
                        if (!ItemAbilities.All(_game).TryGetValue(name, out var info))
                            throw new BuildException($"{w}.abilities[{k}]", $"no ability '{name}' (ctool abilities <word> --all lists them: Chainsaw, cleave, ThreadBotFlamethrowerAttack...)");
                        item.AddAbility(info.Name);
                        _log($"  ability: {info}{(info.GrantedBy.Count == 0 ? " (no game item grants it: try it in the game)" : "")}");
                    }
                }
                if (o.ContainsKey("effects") || o.ContainsKey("keepEffects"))
                {
                    if (!item.IsEquippable) throw new BuildException(w + ".effects", $"effects are for things that are worn or held; '{like.Path}' is not");
                    if (!Bool(o, "keepEffects", w, true)) item.ClearEffects();
                    foreach (var (e, k) in List(o, "effects", w).Select((e, k) => (e, k)))
                    {
                        var made = Effect(e, $"{w}.effects[{k}]");
                        item.AddEffect(made);
                        _log($"  effect: {StaticEffects.Words(made)}");
                    }
                }
                if (o.ContainsKey("range")) item.Range = Num(o, "range", w, 0, 0, 100);
                if (o.ContainsKey("optimalRange")) item.OptimalRange = Num(o, "optimalRange", w, 0, 0, 100);
                if (o.ContainsKey("precision")) item.Precision = Num(o, "precision", w, 0, -1, 1);
                if (o.ContainsKey("burstShots")) item.BurstShots = Int(o, "burstShots", w, 0);
                if (o.ContainsKey("burstPrecision")) item.BurstPrecision = Num(o, "burstPrecision", w, 0, -1, 1);
                if (o.ContainsKey("magazine")) item.Magazine = Int(o, "magazine", w, 0);
                if (o.ContainsKey("energyPerShot")) item.EnergyPerShot = Num(o, "energyPerShot", w, 0, 0, 10000);
                if (o.ContainsKey("impactSpeed")) item.ImpactSpeed = Str(o, "impactSpeed", w);
                if (o.ContainsKey("specialAttack")) item.SpecialAttack = o["specialAttack"] == null ? null : Str(o, "specialAttack", w);
                if (o.ContainsKey("spreadAngle")) item.SpreadAngle = o["spreadAngle"] == null ? (int?)null : Int(o, "spreadAngle", w, 0);
                if (o.ContainsKey("onHit")) item.OnHit = List(o, "onHit", w).Select((h, k) => HitEffect(h, $"{w}.onHit[{k}]")).ToList();
            }
            catch (ArgumentException ex) { throw new BuildException(w, ex.Message); }
            if (o.ContainsKey("icon")) item.Icon = Icon(Str(o, "icon", w), id, w + ".icon");
            if (o.ContainsKey("ownAttacks"))
            {
                if (!item.IsWeapon) throw new BuildException(w + ".ownAttacks", "ownAttacks is for weapons");
                item.SetFlag(CampaignScripts.OwnAttacksOff, !Bool(o, "ownAttacks", w, true));
            }
            if (o.ContainsKey("loot"))
            {
                var loot = List(o, "loot", w).Select((l, k) =>
                {
                    var lw = $"{w}.loot[{k}]";
                    Known(l, lw, "category", "weight", "levels", "notes");
                    var levels = l.ContainsKey("levels") ? Pair(l["levels"], lw + ".levels") : (0, int.MaxValue);
                    return new ItemLoot { Category = Choice(Str(l, "category", lw), ItemDefinition.LootCategories(_game), lw + ".category"), Weight = Math.Max(1, Int(l, "weight", lw, 3)),
                        MinLevel = levels.Item1, MaxLevel = levels.Item2 };
                }).ToList();
                item.Loot = loot;
            }
            if (o.ContainsKey("use"))
            {
                if (o["use"] == null) item.Use = null;
                else
                {
                    var use = Use(Obj(o["use"], w + ".use"), item, w + ".use");
                    try { item.Use = use; }
                    catch (ArgumentException ex) { throw new BuildException(w + ".use", ex.Message); }
                    _log($"  {item.Describe().First(l => l.StartsWith("use:"))}");
                }
            }
            CampaignItems.Save(_game, _campaign, id, item);
            _log($"item {item.Name}: {CampaignItems.LibraryPath(CampaignName, id)} (code {item.Code}, like {like.Path})");
        }

        private List<ItemDamage> Damage(object v, string w)
        {
            // [18, 32] (mechanical), or a list of {"min", "max", "type"}.
            if (v is object[] a && a.Length == 2 && !(a[0] is Dictionary<string, object>))
                return new List<ItemDamage> { new ItemDamage { Min = ToInt(a[0], w), Max = ToInt(a[1], w), Type = "Mechanical" } };
            if (v is object[] list && list.Length > 0)
                return list.Select((x, k) =>
                {
                    var d = Obj(x, $"{w}[{k}]");
                    Known(d, $"{w}[{k}]", "min", "max", "type");
                    return new ItemDamage { Min = Int(d, "min", $"{w}[{k}]", 0), Max = Int(d, "max", $"{w}[{k}]", 0),
                        Type = Choice(Str(d, "type", $"{w}[{k}]", "Mechanical"), ItemDefinition.DamageTypes(_game), $"{w}[{k}].type") };
                }).ToList();
            throw new BuildException(w, "expected [min, max] or a list of {\"min\", \"max\", \"type\"}");
        }

        private ItemHitEffect HitEffect(Dictionary<string, object> h, string w)
        {
            Known(h, w, "effect", "chance", "power", "hidden");
            var name = Str(h, "effect", w);
            var known = HitEffectNames();
            var match = known.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new BuildException(w + ".effect", $"no on-hit effect '{name}' on the game's weapons (ctool hit-effects lists them: {string.Join(", ", known.Take(12))}...)");
            return new ItemHitEffect { Name = match, Chance = Num(h, "chance", w, 1, 0, 1), Power = Int(h, "power", w, 1), Visible = !Bool(h, "hidden", w, false) };
        }

        /// <summary>"use": what using the item does: game jobs ("do", as triggers' jobs), or one of the campaign plugin's scripts:
        /// a buff, removing a buff, mounting a vehicle.</summary>
        private ItemUse Use(Dictionary<string, object> u, ItemDefinition item, string w)
        {
            Known(u, w, "title", "description", "ap", "seconds", "consumed", "animation", "do", "buff", "removeBuff", "mount", "notes");
            var use = new ItemUse
            {
                Title = Str(u, "title", w, "Using"), Description = Str(u, "description", w, ""), ActionPoints = Int(u, "ap", w, 0),
                Milliseconds = (int)Math.Round(Num(u, "seconds", w, 1, 0, 600) * 1000), Consumed = Bool(u, "consumed", w, false),
                Animation = u.ContainsKey("animation") ? Str(u, "animation", w) : null,
            };
            var kinds = new[] { "do", "buff", "removeBuff", "mount" }.Where(u.ContainsKey).ToList();
            if (kinds.Count != 1) throw new BuildException(w, "a use does one of: \"do\" (game jobs), \"buff\", \"removeBuff\", \"mount\"");
            switch (kinds[0])
            {
                case "do":
                    foreach (var (a, k) in Items(u, "do").Select((a, k) => (a, k))) use.Jobs.Add(TriggerJob(a, $"{w}.do[{k}]", n => NpcId(n, $"{w}.do[{k}]")));
                    if (use.Jobs.Count == 0) throw new BuildException(w + ".do", "at least one job");
                    break;
                case "removeBuff":
                    use.Script = CampaignScripts.RemoveBuff;
                    use.Parameters[CampaignScripts.Code] = Id(u, "removeBuff", w);
                    break;
                case "buff":
                {
                    var b = Obj(u["buff"], w + ".buff");
                    var bw = w + ".buff";
                    Known(b, bw, "code", "name", "minutes", "toggle", "icon", "description", "effects", "notes");
                    use.Script = CampaignScripts.Buff;
                    use.Parameters[CampaignScripts.Code] = Id(b, "code", bw);
                    use.Parameters[CampaignScripts.Name] = Str(b, "name", bw);
                    use.Parameters[CampaignScripts.Minutes] = Int(b, "minutes", bw, 0);
                    use.Parameters[CampaignScripts.Toggle] = Bool(b, "toggle", bw, false);
                    use.Parameters[CampaignScripts.Icon] = b.ContainsKey("icon") ? StatusIcon(Str(b, "icon", bw), bw + ".icon") : item.Icon;
                    use.Parameters[CampaignScripts.Description] = Str(b, "description", bw, "");
                    AddEffects(use, b, bw);
                    break;
                }
                case "mount":
                {
                    var m = Obj(u["mount"], w + ".mount");
                    var mw = w + ".mount";
                    Known(m, mw, "code", "name", "look", "icon", "description", "fuel", "minutesPerFuel", "effects", "notes");
                    use.Script = CampaignScripts.Mount;
                    use.Parameters[CampaignScripts.Code] = Id(m, "code", mw);
                    use.Parameters[CampaignScripts.Name] = Str(m, "name", mw);
                    var look = Str(m, "look", mw, "");
                    if (look.Length > 0)
                    {
                        var bodies = new Characters(_game).Models();
                        look = bodies.FirstOrDefault(x => string.Equals(x, look, StringComparison.OrdinalIgnoreCase))
                            ?? throw new BuildException(mw + ".look", $"no body '{look}' (the NPC studio's Look list; ctool characters <name> shows a character's body: power_suit is the Dreadnought, v_xpbl_aegispatroller_ags a jet ski rider)");
                    }
                    use.Parameters[CampaignScripts.Look] = look;
                    use.Parameters[CampaignScripts.LookSprites] = look.Length > 0 ? new CharacterBodies(_game).SpriteComplex(look) : "";
                    use.Parameters[CampaignScripts.Icon] = m.ContainsKey("icon") ? StatusIcon(Str(m, "icon", mw), mw + ".icon") : item.Icon;
                    use.Parameters[CampaignScripts.Description] = Str(m, "description", mw, "");
                    use.Parameters[CampaignScripts.Fuel] = m.ContainsKey("fuel") ? Item(Str(m, "fuel", mw), mw + ".fuel").Code : "";
                    use.Parameters[CampaignScripts.MinutesPerFuel] = Int(m, "minutesPerFuel", mw, 0);
                    if ((string)use.Parameters[CampaignScripts.Fuel] != "" && (int)use.Parameters[CampaignScripts.MinutesPerFuel] <= 0)
                        throw new BuildException(mw + ".minutesPerFuel", "with fuel, the minutes of riding one fuel item buys (e.g. 30)");
                    AddEffects(use, m, mw);
                    break;
                }
            }
            // The tooltip's "Use:" line shows the description: say what it does when the description doesn't.
            if (string.IsNullOrEmpty(use.Description))
                use.Description = use.Script == CampaignScripts.Buff
                    ? $"{use.Parameters[CampaignScripts.Name]} {((int)use.Parameters[CampaignScripts.Minutes] > 0 ? $"for {use.Parameters[CampaignScripts.Minutes]} minutes" : "until used again")}"
                    : use.Script == CampaignScripts.Mount ? $"{use.Parameters[CampaignScripts.Name]}; use again to get off"
                    : use.Script == CampaignScripts.RemoveBuff ? "Ends the effect" : use.Title;
            return use;
        }

        private void AddEffects(ItemUse use, Dictionary<string, object> o, string w)
        {
            int n = 0;
            foreach (var (e, k) in List(o, "effects", w).Select((e, k) => (e, k)))
            {
                var made = Effect(e, $"{w}.effects[{k}]");
                use.Parameters[CampaignScripts.EffectPrefix + n++] = made;
                _log($"  {(use.Script == CampaignScripts.Mount ? "while riding" : "buff")}: {StaticEffects.Words(made)}");
            }
        }

        private Guid? NpcId(string npc, string w) => throw new BuildException(w, "an item's use has no NPC to name: start the dialog without \"with\"");

        /// <summary>{"effect": "&lt;kind&gt;", parameters...}: kinds and parameter names from ctool effects. Skill and attribute names
        /// are checked against the game's.</summary>
        private object Effect(Dictionary<string, object> e, string w)
        {
            var tag = Str(e, "effect", w);
            var kinds = StaticEffects.Kinds(_game);
            if (!kinds.TryGetValue(tag, out var kind))
                throw new BuildException(w + ".effect", $"no effect kind '{tag}' (ctool effects lists them with examples: MBAFE attribute, MSFE1 skill, DE1 night vision, MMSE movement speed...)");
            var logic = new DialogLogic(_game);
            var values = e.Where(kv => kv.Key != "effect" && kv.Key != "notes").ToDictionary(kv => kv.Key, kv => kv.Value);
            foreach (var kv in values)
            {
                var p = kind.Parameter(kv.Key) ?? throw new BuildException($"{w}.{kv.Key}", $"effect {kind.Tag} has no '{kv.Key}' (it has: {string.Join(", ", kind.Parameters.Select(x => x.Name))}; \"value\" names its :V)");
                // Skill and attribute names are text the game looks up: only its own names work.
                var names = p.Name.IndexOf("skill", StringComparison.OrdinalIgnoreCase) >= 0 || p.Key.EndsWith(":SN") ? logic.Skills
                    : p.Name.IndexOf("baseAbility", StringComparison.OrdinalIgnoreCase) >= 0 || p.Key.EndsWith(":BAN") ? logic.Attributes : null;
                if (names != null && kv.Value is string text && !names.Contains(text, StringComparer.Ordinal))
                    throw new BuildException($"{w}.{kv.Key}", $"'{text}' is not one of the game's names: {string.Join(", ", names)}");
            }
            try { return StaticEffects.Make(_game, kind.Tag, values); }
            catch (ArgumentException ex) { throw new BuildException(w, ex.Message); }
        }

        private List<string> _hitEffects;
        private List<string> HitEffectNames() => _hitEffects ?? (_hitEffects = ItemCatalog.HitEffects(_game).Keys.ToList());

        /// <summary>A picture (relative to the description's folder) made into the item's icon, or another item's icon.</summary>
        private string Icon(string text, string id, string w)
        {
            if (Pictures.Contains(Path.GetExtension(text).ToLowerInvariant()))
            {
                var file = Path.IsPathRooted(text) ? text : Path.Combine(BaseFolder ?? Directory.GetCurrentDirectory(), text);
                if (!File.Exists(file)) throw new BuildException(w, $"no picture '{file}'");
                try { return CampaignItems.SaveIcon(_campaign, id, file); }
                catch (Exception ex) when (!(ex is BuildException)) { throw new BuildException(w, $"can't make an icon of '{file}': {ex.Message}"); }
            }
            if (CampaignItems.NamedIcons(_game).ContainsKey(text) || CampaignIcons.Read(_game, _campaign).ContainsKey(text)) return text;   // named icons: the game's (Helmet.Goggles.M:Nightvision), the campaign's
            var other = Item(text, w);
            var icon = ItemDefinition.Open(_game, Core.Items.DefinitionFile(_game, other.Path)).Icon;
            return icon;
        }

        /// <summary>A status effect's icon: one of the game's named icons ("Status.DreadnoughtPiloting", "Sprint"), or an item's icon.</summary>
        private string StatusIcon(string text, string w)
        {
            if (CampaignItems.NamedIcons(_game).ContainsKey(text) || CampaignIcons.Read(_game, _campaign).ContainsKey(text)) return text;
            if (Pictures.Contains(Path.GetExtension(text).ToLowerInvariant()))
                throw new BuildException(w, "a buff's icon is one of the game's named icons (Status.DreadnoughtPiloting, Sprint) or an item's (its name or path); pictures are for items' own icons");
            var other = Item(text, w);
            return ItemDefinition.Open(_game, Core.Items.DefinitionFile(_game, other.Path)).Icon;
        }

        private static double Num(Dictionary<string, object> o, string key, string w, double fallback, double min, double max)
        {
            if (!o.TryGetValue(key, out var v) || v == null) return fallback;
            double d;
            try { d = Convert.ToDouble(v, CultureInfo.InvariantCulture); }
            catch (Exception) { throw new BuildException($"{w}.{key}", $"'{v}' is not a number"); }
            if (d < min || d > max) throw new BuildException($"{w}.{key}", $"{d.ToString(CultureInfo.InvariantCulture)} is outside {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}");
            return d;
        }

        // ================= Stores =================

        private void BuildStore(Dictionary<string, object> s, string w)
        {
            Known(s, w, "name", "from", "restockMinutes", "shipments", "notes");
            var name = Id(s, "name", w);
            var from = Str(s, "from", w, "cc_heidi");
            var template = StoreDocument.FileOf(_game, _campaign, from) ?? throw new BuildException(w + ".from", $"no store '{from}' (ctool stores lists them)");
            var store = StoreDocument.NewFrom(_game, template);
            store.RemoveShipment(store.Shipments[0]);
            if (s.ContainsKey("restockMinutes")) store.RestockMinutes = Int(s, "restockMinutes", w, 0) is int m && m > 0 ? m : (int?)null;
            var shipments = List(s, "shipments", w);
            if (shipments.Count == 0) throw new BuildException(w, "a store needs at least one shipment");
            for (int i = 0; i < shipments.Count; i++)
            {
                var sw = $"{w}.shipments[{i}]";
                var sh = shipments[i];
                Known(sh, sw, "name", "items", "when", "replacesOld", "notes");
                var shipment = store.AddShipment(Str(sh, "name", sw, i == 0 ? "Stock" : $"Shipment {i + 1}"));
                if (sh.ContainsKey("when")) shipment.Condition = Condition(sh["when"], sw + ".when");
                shipment.ReplacesOld = Bool(sh, "replacesOld", sw, false);
                foreach (var (it, k) in List(sh, "items", sw).Select((x, k) => (x, k)))
                {
                    Known(it, $"{sw}.items[{k}]", "item", "count", "notes");
                    shipment.Add(Item(Str(it, "item", $"{sw}.items[{k}]"), $"{sw}.items[{k}]").Path, Int(it, "count", $"{sw}.items[{k}]", 1));
                }
            }
            store.Save(StoreDocument.CampaignFile(_campaign, name));
            _log($"store {name}: {shipments.Count} shipments");
        }

        // ================= NPCs =================

        private List<CharacterEntry> _zoneCharacters;

        private void BuildNpc(Dictionary<string, object> n, string w)
        {
            Known(n, w, "id", "from", "name", "characterId", "level", "gender", "faction", "body", "portrait", "attributes", "skills", "dialog", "store", "gear", "notes");
            var id = Id(n, "id", w);
            var from = Str(n, "from", w);
            var catalog = _characters.GameCatalog();
            // People placed in a zone ("zones\cc10\heidi") take reading every zone (half a minute): only when asked for.
            if (from.StartsWith(Characters.ZonePrefix, StringComparison.OrdinalIgnoreCase))
                catalog = _zoneCharacters ?? (_zoneCharacters = _characters.ZoneCharacters(_characters.Describe(catalog)));
            var entry = catalog.FirstOrDefault(c => string.Equals(c.Definition, from, StringComparison.OrdinalIgnoreCase))
                ?? catalog.FirstOrDefault(c => string.Equals(Path.GetFileName(c.Definition), from, StringComparison.OrdinalIgnoreCase))
                ?? throw new BuildException(w + ".from", $"no game character '{from}' (ctool characters [filter] [--zones] lists them)");
            var npc = _characters.Read(entry);
            npc.Name = Str(n, "name", w, npc.Name);
            npc.Id = Str(n, "characterId", w, CampaignName.ToLowerInvariant() + "_" + id);
            if (n.ContainsKey("level")) npc.Level = Int(n, "level", w, npc.Level);
            if (n.ContainsKey("gender")) npc.Gender = Choice(Str(n, "gender", w), npc.Genders, w + ".gender");
            if (n.ContainsKey("faction")) npc.Faction = Str(n, "faction", w);
            if (n.ContainsKey("body"))
            {
                npc.Model = Str(n, "body", w);
                var bodies = _characters.Models();
                if (bodies.Count > 0 && !bodies.Contains(npc.Model, StringComparer.OrdinalIgnoreCase))
                    throw new BuildException(w + ".body", $"the game has no body '{npc.Model}': use a body that ctool characters shows (e.g. \"scavle3\", \"rb\")");
            }
            if (n.ContainsKey("portrait")) npc.Portrait = Str(n, "portrait", w);
            Stats(n, "attributes", w, npc.Attributes);
            Stats(n, "skills", w, npc.Skills);
            if (n.ContainsKey("gear"))
            {
                var g = Obj(n["gear"], w + ".gear");
                Known(g, w + ".gear", "randomGear", "wear", "carry", "notes");
                var gear = new NpcGear(_game, npc);
                if (g.ContainsKey("randomGear") && !Bool(g, "randomGear", w + ".gear", true))
                    foreach (var r in gear.Random) gear.RemoveRandom(r);
                foreach (var (it, k) in List(g, "wear", w + ".gear").Select((x, k) => (x, k)))
                {
                    var iw = $"{w}.gear.wear[{k}]";
                    var info = Item(Str(it, "item", iw), iw);
                    gear.Add(info.Path, Int(it, "count", iw, 1));
                    if (gear.Equip(gear.Carried.Last(c => c.Path == info.Path)) == null) throw new BuildException(iw, $"{info.Name} fits no slot");
                }
                foreach (var (it, k) in List(g, "carry", w + ".gear").Select((x, k) => (x, k)))
                {
                    var iw = $"{w}.gear.carry[{k}]";
                    gear.Add(Item(Str(it, "item", iw), iw).Path, Int(it, "count", iw, 1));
                }
            }
            var store = n.ContainsKey("store") ? Str(n, "store", w) : null;
            _characters.Save(_campaign, id, npc, n.ContainsKey("dialog") ? Str(n, "dialog", w) : null, store);
            _npcSpecs[id] = n;
            _log($"npc {id}: {npc.Name} from {entry.Definition}");
        }

        private void Stats(Dictionary<string, object> n, string key, string w, List<Stat> stats)
        {
            if (!n.ContainsKey(key)) return;
            foreach (var kv in Obj(n[key], $"{w}.{key}"))
            {
                var stat = stats.FirstOrDefault(s => string.Equals(s.Name, kv.Key, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(s.Name?.Replace(" ", ""), kv.Key.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
                    ?? throw new BuildException($"{w}.{key}.{kv.Key}", $"no such {key.TrimEnd('s')}; known: {string.Join(", ", stats.Select(s => s.Name))}");
                stat.Value = ToInt(kv.Value, $"{w}.{key}.{kv.Key}");
            }
        }

        // ================= Dialogs =================

        private void BuildDialog(Dictionary<string, object> d, string w)
        {
            Known(d, w, "name", "npc", "start", "notes");
            var name = Str(d, "name", w);
            if (name.IndexOf('/') >= 0) name = name.Replace('/', '\\');
            var npcId = d.ContainsKey("npc") ? Str(d, "npc", w) : "npc";
            if (_npcSpecs.TryGetValue(npcId, out var spec)) npcId = Str(spec, "characterId", w, CampaignName.ToLowerInvariant() + "_" + npcId);
            var doc = DialogDocument.New(_game, name, npcId, "");
            foreach (var n in doc.Start.Next.ToList()) doc.Unlink(doc.Start, n);
            var ids = new Dictionary<string, DialogNode>(StringComparer.Ordinal);
            var gotos = new List<(DialogNode From, string To, string Where)>();
            var start = List(d, "start", w);
            if (start.Count == 0) throw new BuildException(w + ".start", "a dialog needs at least one NPC line");
            for (int i = 0; i < start.Count; i++) doc.Link(doc.Start, NpcLine(doc, start[i], $"{w}.start[{i}]", ids, gotos));
            foreach (var (from, to, where) in gotos)
            {
                if (!ids.TryGetValue(to, out var target)) throw new BuildException(where, $"goto '{to}': no NPC line with that id in this dialog");
                if (target.Kind != DialogNodeKind.Npc) throw new BuildException(where, $"goto '{to}': only NPC lines can be gone to");
                doc.Link(from, target);
            }
            doc.Save(Path.Combine(_campaign, "data", "Dialogs", name + ".udlg"));
            _log($"dialog {name}: {doc.Nodes().Count - 1} steps");
        }

        private DialogNode NpcLine(DialogDocument doc, object o, string w, Dictionary<string, DialogNode> ids, List<(DialogNode, string, string)> gotos)
        {
            var l = Obj(o, w);
            Known(l, w, "id", "say", "if", "any", "do", "answers", "then", "goto", "notes");
            var node = doc.NewNpcLine(GameText(Str(l, "say", w, "")));
            Common(l, w, node, ids);
            var answers = List(l, "answers", w);
            for (int i = 0; i < answers.Count; i++)
            {
                var aw = $"{w}.answers[{i}]";
                var a = answers[i];
                Known(a, aw, "id", "say", "if", "any", "do", "then", "goto", "notes");
                var answer = doc.NewAnswer(GameText(Str(a, "say", aw)));
                Common(a, aw, answer, ids);
                doc.Link(node, answer);
                Next(doc, a, aw, answer, ids, gotos);
            }
            Next(doc, l, w, node, ids, gotos);
            return node;
        }

        private void Next(DialogDocument doc, Dictionary<string, object> o, string w, DialogNode from, Dictionary<string, DialogNode> ids, List<(DialogNode, string, string)> gotos)
        {
            if (o.ContainsKey("goto")) gotos.Add((from, Str(o, "goto", w), w + ".goto"));
            var then = o.ContainsKey("then") ? (o["then"] is object[] arr ? arr.ToList() : new List<object> { o["then"] }) : new List<object>();
            for (int i = 0; i < then.Count; i++) doc.Link(from, NpcLine(doc, then[i], $"{w}.then[{i}]", ids, gotos));
        }

        private void Common(Dictionary<string, object> o, string w, DialogNode node, Dictionary<string, DialogNode> ids)
        {
            if (o.ContainsKey("id"))
            {
                var id = Str(o, "id", w);
                if (ids.ContainsKey(id)) throw new BuildException(w + ".id", $"two steps have the id '{id}'");
                ids[id] = node;
            }
            if (o.ContainsKey("if")) node.Condition = Conditions(o["if"], w + ".if", Bool(o, "any", w, false));
            foreach (var (a, i) in Items(o, "do").Select((a, i) => (a, i))) node.Actions.Add(DialogAction(a, $"{w}.do[{i}]"));
        }

        // ================= Conditions and actions =================

        private object Conditions(object o, string w, bool any)
        {
            var list = o is object[] arr ? arr.ToList() : new List<object> { o };
            var made = list.Select((c, i) => Condition(c, list.Count == 1 ? w : $"{w}[{i}]")).ToList();
            return made.Count == 1 ? made[0] : _logic.Combine(!any, made);
        }

        private object Condition(object o, string w)
        {
            var c = Obj(o, w);
            if (c.ContainsKey("var"))
            {
                var path = VarPath(Str(c, "var", w), w);
                if (c.ContainsKey("is")) return _logic.VariableIs(path, Bool(c, "is", w, true));
                var op = Str(c, "op", w, "=");
                op = op == "!=" || op == "<>" ? "≠" : op == "==" ? "=" : op;
                if (!DialogLogic.Comparisons.Contains(op)) throw new BuildException(w + ".op", $"'{op}': one of = != > < >= <=");
                return _logic.NumberIs(path, op, Int(c, "value", w, 0));
            }
            if (c.ContainsKey("skill")) return _logic.SkillAtLeast(Choice(Str(c, "skill", w), _logic.Skills, w + ".skill"), Int(c, "min", w, 0));
            if (c.ContainsKey("attribute")) return _logic.AttributeAtLeast(Choice(Str(c, "attribute", w), _logic.Attributes, w + ".attribute"), Int(c, "min", w, 0));
            if (c.ContainsKey("hasItem")) return _logic.HasItem(Item(Str(c, "hasItem", w), w).Code, Int(c, "count", w, 1));
            if (c.ContainsKey("gender")) return _logic.PlayerGender(Choice(Str(c, "gender", w), _logic.Genders, w + ".gender"));
            throw new BuildException(w, "a condition is one of: {\"var\", \"is\"}, {\"var\", \"op\", \"value\"}, {\"skill\", \"min\"}, {\"attribute\", \"min\"}, {\"hasItem\", \"count\"}, {\"gender\"}");
        }

        private object DialogAction(Dictionary<string, object> a, string w)
        {
            if (a.ContainsKey("set"))
            {
                var path = VarPath(Str(a, "set", w), w);
                return a["to"] is bool b ? _logic.SetVariable(path, b) : _logic.SetNumber(path, Int(a, "to", w, 0));
            }
            if (a.ContainsKey("add")) return _logic.AddToNumber(VarPath(Str(a, "add", w), w), Int(a, "value", w, 1));
            if (a.ContainsKey("startQuest")) return _logic.StartQuest(QuestRef(Str(a, "startQuest", w)));
            if (a.ContainsKey("completeQuest")) return _logic.CompleteQuest(QuestRef(Str(a, "completeQuest", w)));
            if (a.ContainsKey("failQuest")) return _logic.FailQuest(QuestRef(Str(a, "failQuest", w)));
            if (a.ContainsKey("takeItem")) return _logic.TakeItem(Item(Str(a, "takeItem", w), w).Code, Int(a, "count", w, 1));
            if (a.ContainsKey("giveItem")) return _logic.GiveItem(Item(Str(a, "giveItem", w), w).Path, Int(a, "count", w, 1));
            if (a.ContainsKey("giveXp")) return _logic.GiveExperience(Int(a, "giveXp", w, 0));
            if (a.ContainsKey("trade")) return _logic.StartTrading();
            if (a.ContainsKey("travel")) return _logic.TravelTo(Str(a, "travel", w), Str(a, "waypoint", w, "Start"));
            throw new BuildException(w, "a dialog action is one of: set/to, add/value, startQuest, completeQuest, failQuest, takeItem/count, giveItem/count, giveXp, trade, travel/waypoint");
        }

        private List<string> _factions;

        private object TriggerJob(Dictionary<string, object> a, string w, Func<string, Guid?> npcIds)
        {
            if (a.ContainsKey("set"))
            {
                var path = VarPath(Str(a, "set", w), w);
                return a["to"] is bool b ? _jobs.SetVariable(path, b) : _jobs.SetVariable(path, Int(a, "to", w, 0));
            }
            if (a.ContainsKey("heal")) return _jobs.Heal(Int(a, "heal", w, 0) is int h && h > 0 ? h : throw new BuildException(w + ".heal", "an amount of health above 0"));
            if (a.ContainsKey("setFaction"))
            {
                var faction = Str(a, "setFaction", w);
                var known = _factions ?? (_factions = new Characters(_game).Factions());
                if (!known.Contains(faction, StringComparer.OrdinalIgnoreCase)) throw new BuildException(w + ".setFaction", $"no faction '{faction}' (ctool factions lists them)");
                return _jobs.SetFaction(known.First(f => string.Equals(f, faction, StringComparison.OrdinalIgnoreCase)), a.ContainsKey("of") ? npcIds(Str(a, "of", w)) : null);
            }
            if (a.ContainsKey("startQuest")) return _jobs.StartQuest(QuestRef(Str(a, "startQuest", w)));
            if (a.ContainsKey("completeQuest")) return _jobs.CompleteQuest(QuestRef(Str(a, "completeQuest", w)));
            if (a.ContainsKey("failQuest")) return _jobs.FailQuest(QuestRef(Str(a, "failQuest", w)));
            if (a.ContainsKey("giveItem")) return _jobs.GiveItem(Item(Str(a, "giveItem", w), w).Path, Int(a, "count", w, 1));
            if (a.ContainsKey("travel")) return _jobs.TravelTo(Str(a, "travel", w), Str(a, "waypoint", w, "Start"));
            if (a.ContainsKey("startDialog"))
            {
                // Without an NPC the dialog needs a speaker name: the game's job otherwise takes the speaker from what it was
                // handed: nothing from a trigger, a crash. (A use hands the object, which works; its name is set anyway.)
                var npc = a.ContainsKey("with") ? npcIds(Str(a, "with", w)) : null;
                return _jobs.StartDialog(Str(a, "startDialog", w), npc, npc == null ? Str(a, "speaker", w, _speaker) : null);
            }
            throw new BuildException(w, "a trigger job is one of: set/to, startQuest, completeQuest, failQuest, giveItem/count, startDialog/with, travel/waypoint, heal, setFaction/of");
        }

        // ================= Zones =================

        private object Locale(World world, Dictionary<string, object> z, string w, string name)
        {
            var locale = world.NewLocaleLike(name, Str(z, "title", w, name), Str(z, "like", w, "cc7"));
            if (z.ContainsKey("level")) locale.SetProp("BaseLevel", Int(z, "level", w, 1));
            return locale;
        }

        /// <summary>The speaker name of dialogs started without an NPC: the zone's title, or a usable object's name.</summary>
        private string _speaker = " ";

        private void BuildZone(Dictionary<string, object> z, string w)
        {
            _speaker = z.ContainsKey("title") ? Str(z, "title", w) : z.ContainsKey("name") ? Str(z, "name", w) : Str(z, "base", w);
            Known(z, w, "name", "title", "like", "level", "base", "width", "height", "floor", "paint", "walls", "objects", "npcs", "creatures", "waypoints", "exits", "hatches", "triggers", "guarded", "light", "notes");
            ZoneDocument doc;
            if (z.ContainsKey("base"))
            {
                var baseName = Str(z, "base", w);
                // From the required campaigns or the game, not this campaign's own copy: a rebuild would edit the previous
                // build's result and add its waypoints, exits and NPCs a second time. A zone only this campaign has (made in
                // the editor) is edited in place.
                bool Named(ZoneEntry e) => string.Equals(e.Name, baseName, StringComparison.OrdinalIgnoreCase);
                var entry = ZoneDocument.Catalog(_game, _requires).FirstOrDefault(Named)
                    ?? ZoneDocument.Catalog(_game, new[] { _campaign }).FirstOrDefault(Named)
                    ?? throw new BuildException(w + ".base", $"no zone '{baseName}' in the game or the campaigns (ctool zones lists them)");
                doc = ZoneDocument.Open(_game, entry);
            }
            else
            {
                var name = Str(z, "name", w);
                if (!CampaignAssets.IsValidId(name)) throw new BuildException(w + ".name", "letters, digits, _ and - only");
                int width = Int(z, "width", w, 20), height = Int(z, "height", w, 20);
                if (width < 3 || height < 3 || width > 200 || height > 200) throw new BuildException(w, "width and height: 3 to 200 tiles");
                var floor = z.ContainsKey("floor") ? Blueprint(Str(z, "floor", w), w + ".floor", "TrT") : null;
                var lighting = Zones.Area(new Zones(_game).ReadZone(Path.Combine(_game.DataDirectory, @"Maps\Locale\Static", Str(z, "like", w, "cc7") + ".uz")));
                doc = ZoneDocument.New(_game, name, width, height, _blueprints, floor, lighting);
                // A new zone has a waypoint Start in its middle; listed waypoints replace it.
                if (List(z, "waypoints", w).Count > 0)
                    foreach (var wp in doc.Waypoints(doc.Area(0)).ToList()) doc.DeleteWaypoint(wp);
            }
            var area = doc.Area(0);
            if (z.ContainsKey("light"))
            {
                // The area's light as three colors (ctool zones --light shows the game's): replaces what "like" copied.
                var lw = w + ".light";
                var l = Obj(z["light"], lw);
                Known(l, lw, "min", "max", "start", "notes");
                Microsoft.Xna.Framework.Color? C(string k)
                {
                    if (!l.ContainsKey(k)) return null;
                    try { return Light.Make(((l[k] as object[]) ?? new object[0]).Select(v => ToInt(v, $"{lw}.{k}")).ToList()); }
                    catch (ArgumentException e) { throw new BuildException($"{lw}.{k}", e.Message); }
                }
                Light.Set(area, C("min"), C("max"), C("start"));
                Light.Bake(area, true);
            }
            var size = area.Prop("Size");
            int W = size.Get<int>("W"), H = size.Get<int>("H");
            bool Inside(int x, int y) => x >= 0 && y >= 0 && x < W && y < H;
            var placedNpcs = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

            // Floors.
            foreach (var (p, i) in List(z, "paint", w).Select((p, i) => (p, i)))
            {
                var pw = $"{w}.paint[{i}]";
                Known(p, pw, "floor", "rect", "at", "mix", "notes");
                var bp = Blueprint(Str(p, "floor", pw), pw + ".floor", "TrT");
                void PaintTile(int x, int y, Point? frame)
                {
                    var all = area.Prop("Entities").Items().ToList();
                    foreach (var old in Entities.At(all, x, y).Where(e => (bool)e.Prop("IsFloor")).ToList()) doc.Delete(area, old);
                    var e = doc.Place(area, _blueprints, bp, new Vector3(x, y, 0));
                    if (frame != null) SetFrame(e, frame.Value);
                }
                if (bp.Area != null)
                {
                    // An area floor goes down whole, its top-left tile at "at", each tile with its own part of the picture
                    // (as the map editor places it); tiles outside the zone are left out.
                    if (!p.ContainsKey("at")) throw new BuildException(pw, $"'{bp.Path}' is an area floor ({bp.Area.GetLength(0)}x{bp.Area.GetLength(1)} tiles): give \"at\": [x, y], its top-left tile");
                    var (ax, ay) = Pair(p["at"], pw + ".at");
                    for (int y = 0; y < bp.Area.GetLength(1); y++)
                        for (int x = 0; x < bp.Area.GetLength(0); x++)
                            if (bp.Area[x, y] && Inside(ax + x, ay + y)) PaintTile(ax + x, ay + y, new Point(x, y));
                    continue;
                }
                // "mix": true gives each tile one of the floor's variants at random (the same ones on every build).
                var frames = Bool(p, "mix", pw, false) ? Frames(bp) : new Point(1, 1);
                var random = new Random(i * 7919 + 17);
                foreach (var (x, y) in Rect(p, pw, W, H, outline: false))
                {
                    int n = random.Next(frames.X * frames.Y);
                    PaintTile(x, y, frames.X * frames.Y > 1 ? new Point(n % frames.X, n / frames.X) : (Point?)null);
                }
            }

            // Walls: rectangles (outline or filled), lines; gaps left open; then joined.
            var wallSpots = new List<(int, int)>();
            foreach (var (o, i) in List(z, "walls", w).Select((o, i) => (o, i)))
            {
                var ww = $"{w}.walls[{i}]";
                Known(o, ww, "wall", "rect", "line", "fill", "gaps", "notes");
                var bp = Blueprint(Str(o, "wall", ww), ww + ".wall", "WlT");
                var gaps = new HashSet<(int, int)>(List(o, "gaps", ww, raw: true).Select((g, k) => Pair(g, $"{ww}.gaps[{k}]")));
                IEnumerable<(int, int)> tiles = o.ContainsKey("line") ? Line(o["line"], ww + ".line") : Rect(o, ww, W, H, outline: !Bool(o, "fill", ww, false));
                foreach (var t in tiles.Where(t => !gaps.Contains(t)))
                {
                    if (!Inside(t.Item1, t.Item2)) throw new BuildException(ww, $"tile {t.Item1},{t.Item2} is outside the zone ({W}x{H})");
                    doc.Place(area, _blueprints, bp, new Vector3(t.Item1, t.Item2, 0));
                    wallSpots.Add(t);
                }
            }
            if (wallSpots.Count > 0)
            {
                var all = area.Prop("Entities").Items().ToList();
                var walls = wallSpots.SelectMany(t => Entities.At(all, t.Item1, t.Item2)).Where(e => e.Prop("Aspects").Items().Any(a => _game.TypeForTag("WEA").IsInstanceOfType(a))).Distinct().ToList();
                doc.ConnectWalls(area, walls);
            }

            // Objects and creatures from the palette, campaign NPCs.
            var patrols = new List<(object Entity, object Patrol, string W)>();
            var objectSettings = new List<(object Entity, Dictionary<string, object> O, string W)>();
            foreach (var (o, i) in List(z, "objects", w).Select((o, i) => (o, i)))
            {
                var ow = $"{w}.objects[{i}]";
                Known(o, ow, "item", "at", "facing", "frame", "owner", "lock", "contents", "loot", "onOpen", "onClose", "use", "notes");
                var bp = Blueprint(Str(o, "item", ow), ow + ".item", null);
                object e;
                try { e = doc.Place(area, _blueprints, bp, At(o, ow, W, H)); }
                catch (BuildException) { throw; }
                catch (Exception ex) { throw new BuildException(ow + ".item", $"'{bp.Path}' can't be made outside the game ({(ex.InnerException ?? ex).Message}); pick another item"); }
                Facing(e, o, ow);
                if (o.ContainsKey("frame"))
                {
                    // One frame of a picture with several (variants, turned versions): [column, row], from 0.
                    var (fx, fy) = Pair(o["frame"], ow + ".frame");
                    if (!SetFrame(e, new Point(fx, fy))) throw new BuildException(ow + ".frame", "this item has no picture of its own to pick a frame of");
                }
                objectSettings.Add((e, o, ow));
            }
            foreach (var (o, i) in List(z, "creatures", w).Select((o, i) => (o, i)))
            {
                var cw = $"{w}.creatures[{i}]";
                Known(o, cw, "creature", "at", "facing", "name", "patrol", "notes");
                var e = doc.Place(area, _blueprints, Blueprint(Str(o, "creature", cw), cw + ".creature", "ChT"), At(o, cw, W, H));
                Facing(e, o, cw);
                if (o.ContainsKey("patrol")) patrols.Add((e, o["patrol"], cw + ".patrol"));
                if (o.ContainsKey("name")) placedNpcs[Str(o, "name", cw)] = (Guid)e.Get("E2:I");
            }
            foreach (var (o, i) in List(z, "npcs", w).Select((o, i) => (o, i)))
            {
                var nw = $"{w}.npcs[{i}]";
                Known(o, nw, "npc", "at", "facing", "patrol", "notes");
                var id = Str(o, "npc", nw);
                var bp = _blueprints.Campaign(_campaign).FirstOrDefault(b => b.Template == "ChT" && string.Equals(Path.GetFileName(b.Path), "npc_" + id, StringComparison.OrdinalIgnoreCase))
                    ?? throw new BuildException(nw + ".npc", $"no campaign NPC '{id}' (define it under \"npcs\")");
                var e = doc.Place(area, _blueprints, bp, At(o, nw, W, H));
                Facing(e, o, nw);
                if (o.ContainsKey("patrol")) patrols.Add((e, o["patrol"], nw + ".patrol"));
                placedNpcs[id] = (Guid)e.Get("E2:I");
            }

            // Doors' and containers' owners, locks, contents and jobs (after the NPCs: jobs may talk with one).
            foreach (var (e, o, ow) in objectSettings.Where(x => x.O.ContainsKey("use")))
                UseSettings(doc, area, e, o, ow, name => placedNpcs.TryGetValue(name, out var g) ? g : throw new BuildException(ow, $"startDialog with '{name}': no NPC of that id placed in this zone"));
            foreach (var (e, o, ow) in objectSettings)
                ObjectSettings(e, o, ow, name => placedNpcs.TryGetValue(name, out var g) ? g : throw new BuildException(ow, $"startDialog with '{name}': no NPC of that id placed in this zone"));

            // Waypoints, exits, triggers.
            var zones = new Zones(_game);
            foreach (var (o, i) in List(z, "waypoints", w).Select((o, i) => (o, i)))
            {
                var pw = $"{w}.waypoints[{i}]";
                Known(o, pw, "name", "at", "facing", "notes");
                doc.AddWaypoint(area, Str(o, "name", pw), At(o, pw, W, H), Choice(Str(o, "facing", pw, "South"), zones.Directions, pw + ".facing"));
            }
            // Patrols, once the waypoints are there: { "route": [waypoints], "wait": seconds, "face": true }.
            var waypointNames = new HashSet<string>(doc.Waypoints(area).Select(x => (string)x.Prop("Name")), StringComparer.Ordinal);
            foreach (var (e, p, pw) in patrols)
            {
                var patrol = Obj(p, pw);
                Known(patrol, pw, "route", "wait", "face", "notes");
                var route = Strings(patrol, "route", pw);
                if (route.Count < 2) throw new BuildException(pw + ".route", "at least 2 waypoints to walk between");
                foreach (var r in route.Where(r => !waypointNames.Contains(r)))
                    throw new BuildException(pw + ".route", $"no waypoint '{r}' in this zone (add it under \"waypoints\")");
                var ai = new NpcBehaviour(_game, e);
                if (!ai.Exists) throw new BuildException(pw, "this one has no AI to patrol with");
                if (!ai.CanPatrol) _log($"note: {pw}: its behaviour {ai.Behaviour} isn't one the game's patrolling NPCs use; it may stand still");
                ai.SetPatrol(route, Int(patrol, "wait", pw, 10), Bool(patrol, "face", pw, true));
            }
            // Hatches ("Go Down"): to a waypoint of another zone ("to") or of this one; with an owner or a lock like objects.
            foreach (var (o, i) in List(z, "hatches", w).Select((o, i) => (o, i)))
            {
                var hw = $"{w}.hatches[{i}]";
                Known(o, hw, "at", "to", "arrive", "open", "owner", "lock", "notes");
                var (x, y) = Pair(o.ContainsKey("at") ? o["at"] : throw new BuildException(hw, "\"at\": [x, y] is missing"), hw + ".at");
                if (!Inside(x, y)) throw new BuildException(hw + ".at", $"{x},{y} is outside the zone ({W}x{H})");
                var to = Str(o, "to", hw, "");
                var arrive = Str(o, "arrive", hw);
                if (to.Length == 0 && !waypointNames.Contains(arrive)) throw new BuildException(hw + ".arrive", $"no waypoint '{arrive}' in this zone (or give \"to\": another zone)");
                var hatch = Hatch.Place(_game, doc, area, _blueprints, x, y, to.Length == 0 ? null : to, arrive, Bool(o, "open", hw, false));
                ObjectSettings(hatch.Entity, o, hw, name => throw new BuildException(hw, "hatches run no jobs"));
            }
            foreach (var (o, i) in List(z, "exits", w).Select((o, i) => (o, i)))
            {
                var xw = $"{w}.exits[{i}]";
                Known(o, xw, "name", "rect", "to", "arrive", "notes");
                var r = RectBox(o, xw, W, H);
                doc.AddExit(area, Str(o, "name", xw, $"to_{Str(o, "to", xw)}"), new Point(r.X, r.Y), r.W, r.H, Str(o, "to", xw), Str(o, "arrive", xw, "Start"));
            }
            foreach (var (o, i) in List(z, "triggers", w).Select((o, i) => (o, i)))
            {
                var tw = $"{w}.triggers[{i}]";
                Known(o, tw, "name", "rect", "once", "playerOnly", "if", "any", "onEnter", "onLeave", "notes");
                var r = RectBox(o, tw, W, H);
                var t = doc.AddScriptTrigger(area, Str(o, "name", tw, $"trigger{i + 1}"), new Point(r.X, r.Y), r.W, r.H);
                t.Repeat = !Bool(o, "once", tw, true);
                t.PlayerOnly = Bool(o, "playerOnly", tw, true);
                if (o.ContainsKey("if")) t.Condition = Conditions(o["if"], tw + ".if", Bool(o, "any", tw, false));
                Guid? Npc(string name) => placedNpcs.TryGetValue(name, out var g) ? g : throw new BuildException(tw, $"startDialog with '{name}': no NPC of that id placed in this zone");
                foreach (var (a, k) in Items(o, "onEnter").Select((a, k) => (a, k))) t.OnEnter.Add(TriggerJob(a, $"{tw}.onEnter[{k}]", Npc));
                foreach (var (a, k) in Items(o, "onLeave").Select((a, k) => (a, k))) t.OnLeave.Add(TriggerJob(a, $"{tw}.onLeave[{k}]", Npc));
            }
            foreach (var (o, i) in List(z, "guarded", w).Select((o, i) => (o, i)))
            {
                var gw = $"{w}.guarded[{i}]";
                Known(o, gw, "name", "rect", "guards", "intruders", "once", "range", "notes");
                var r = RectBox(o, gw, W, H);
                var guards = Strings(o, "guards", gw);
                if (guards.Count == 0) throw new BuildException(gw + ".guards", "name the factions who guard it, e.g. [\"coreCity\"] (ctool factions lists them)");
                var g = _jobs.AddGuardedArea(area, Str(o, "name", gw, $"guarded{i + 1}"), new Point(r.X, r.Y), r.W, r.H, guards);
                if (o.ContainsKey("intruders")) { g.Targets.Clear(); g.Targets.AddRange(Strings(o, "intruders", gw)); }
                g.Repeat = !Bool(o, "once", gw, false);
                g.Range = Int(o, "range", gw, 0);
            }
            doc.Save(_campaign, everything: true);
            _log($"zone {doc.Name}: {W}x{H}, {area.Prop("Entities").Items().Count()} static entities");
        }

        /// <summary>React modes of an owner: who turns hostile when someone else uses the thing (PlacedObject.HostilityModes).</summary>
        private static readonly string[] ReactModes = { "none", "seen", "zone", "faction" };

        /// <summary>A door's or container's owner, lock, contents and jobs (AGENT-GUIDE.md: objects).</summary>
        private void ObjectSettings(object entity, Dictionary<string, object> o, string w, Func<string, Guid?> npcIds)
        {
            var obj = new PlacedObject(_game, entity);
            bool any = o.ContainsKey("owner") || o.ContainsKey("lock") || o.ContainsKey("contents") || o.ContainsKey("loot") || o.ContainsKey("onOpen") || o.ContainsKey("onClose");
            if (!any) return;
            if (obj.Usable == null && (o.ContainsKey("contents") || o.ContainsKey("loot") || o.ContainsKey("onOpen") || o.ContainsKey("onClose")) && obj.HasSettings)
                throw new BuildException(w, "a hatch or a usable object takes an owner and a lock, not contents, loot or opening jobs (a usable object: \"use\": { \"do\": ... })");
            if (!obj.HasSettings) throw new BuildException(w, "owner, lock, contents, onOpen and onClose are for doors and containers; this palette item is neither (ctool palette --kind door, --kind container: some crates are only scenery)");
            if (o.ContainsKey("owner"))
            {
                var ow = w + ".owner";
                var owner = Obj(o["owner"], ow);
                Known(owner, ow, "protectors", "owners", "protectorNpcs", "ownerNpcs", "react", "notes");
                obj.AddOwner();
                obj.OwnerList("PEA:PF").AddRange(Strings(owner, "protectors", ow));
                obj.OwnerList("PEA:OF").AddRange(Strings(owner, "owners", ow));
                obj.OwnerList("PEA:P").AddRange(Strings(owner, "protectorNpcs", ow));
                obj.OwnerList("PEA:O").AddRange(Strings(owner, "ownerNpcs", ow));
                if (obj.OwnerList("PEA:PF").Count + obj.OwnerList("PEA:P").Count == 0)
                    throw new BuildException(ow, "name who protects it: \"protectors\": [factions] (ctool factions) or \"protectorNpcs\": [character ids]");
                obj.HostilityMode = Array.IndexOf(ReactModes, Choice(Str(owner, "react", ow, "seen"), ReactModes, ow + ".react"));
            }
            if (o.ContainsKey("lock"))
            {
                var lw = w + ".lock";
                var l = Obj(o["lock"], lw);
                Known(l, lw, "skill", "electronic", "pickable", "locked", "key", "keyUsedUp", "relock", "onUnlock", "notes");
                obj.AddLock(Int(l, "skill", lw, 50));
                obj.Locked = Bool(l, "locked", lw, true);
                obj.Electronic = Bool(l, "electronic", lw, false);
                obj.Pickable = Bool(l, "pickable", lw, true);
                if (l.ContainsKey("key")) obj.KeyCode = Item(Str(l, "key", lw), lw + ".key").Code;
                obj.KeyConsumed = Bool(l, "keyUsedUp", lw, false);
                obj.Relockable = Bool(l, "relock", lw, false);
                if (!obj.Pickable && obj.KeyCode == null && obj.Locked) _log($"note: {lw}: locked, can't be picked and has no key: only a script opens it");
                foreach (var (a, k) in Items(l, "onUnlock").Select((a, k) => (a, k))) obj.OnUnlock.Add(TriggerJob(a, $"{lw}.onUnlock[{k}]", npcIds));
            }
            if (o.ContainsKey("contents"))
            {
                if (!obj.IsContainer) throw new BuildException(w + ".contents", "only containers have contents (ctool palette --kind container)");
                foreach (var (c, k) in List(o, "contents", w).Select((c, k) => (c, k)))
                {
                    var cw = $"{w}.contents[{k}]";
                    Known(c, cw, "item", "count", "notes");
                    int count = Int(c, "count", cw, 1);
                    if (count < 1) throw new BuildException(cw + ".count", "1 or more");
                    obj.AddItem(Item(Str(c, "item", cw), cw + ".item").Path, count);
                }
            }
            if (o.ContainsKey("loot"))
            {
                if (!obj.IsContainer) throw new BuildException(w + ".loot", "only containers have loot (ctool palette --kind container)");
                var categories = PlacedObject.LootCategories(_game);
                foreach (var (l, k) in List(o, "loot", w).Select((l, k) => (l, k)))
                {
                    var lw = $"{w}.loot[{k}]";
                    Known(l, lw, "category", "count", "levels", "chance", "notes");
                    var (from, to) = l.ContainsKey("levels") ? Pair(l["levels"], lw + ".levels") : (1, 10);
                    if (from < 1 || to < from) throw new BuildException(lw + ".levels", "[from, to]: from 1, to at least from");
                    int chance = Int(l, "chance", lw, 100), count = Int(l, "count", lw, 1);
                    if (chance < 1 || chance > 100) throw new BuildException(lw + ".chance", "a percentage, 1 to 100");
                    if (count < 1) throw new BuildException(lw + ".count", "1 or more");
                    obj.AddRandomLoot(Choice(Str(l, "category", lw), categories, lw + ".category"), from, to, count, chance / 100f);
                }
            }
            foreach (var (a, k) in Items(o, "onOpen").Select((a, k) => (a, k))) obj.OnOpen.Add(TriggerJob(a, $"{w}.onOpen[{k}]", npcIds));
            foreach (var (a, k) in Items(o, "onClose").Select((a, k) => (a, k))) obj.OnClose.Add(TriggerJob(a, $"{w}.onClose[{k}]", npcIds));
        }

        /// <summary>A usable object (cc22's "Climb up" crates): clicked, it runs its jobs. Into the layer, as the game's are.</summary>
        private void UseSettings(ZoneDocument doc, object area, object entity, Dictionary<string, object> o, string w, Func<string, Guid?> npcIds)
        {
            var uw = w + ".use";
            var use = Obj(o["use"], uw);
            Known(use, uw, "name", "cursor", "sides", "do", "notes");
            var obj = new PlacedObject(_game, entity);
            if (!obj.CanMakeUsable)
                throw new BuildException(uw, "only plain objects can be made usable (doors and containers: onOpen; NPCs: a dialog)");
            if (doc.Layer != null && !doc.IsLayerEntity(area, entity))
            {
                doc.Delete(area, entity);
                doc.Restore(area, entity, toLayer: true);
            }
            obj.AddUse();
            obj.Name = Str(use, "name", uw, "Use");
            var cursors = new[] { "use", "travel", "look" };
            obj.Cursor = new[] { 0, 4, 1 }[Array.IndexOf(cursors, Choice(Str(use, "cursor", uw, "use"), cursors, uw + ".cursor"))];
            if (use.ContainsKey("sides"))
            {
                var sides = Strings(use, "sides", uw).Select((s, i) => Choice(s, new[] { "North", "East", "South", "West" }, $"{uw}.sides[{i}]")).ToList();
                if (sides.Count == 0) throw new BuildException(uw + ".sides", "at least one of North, East, South, West");
                obj.Sides = sides;
            }
            var jobs = Items(use, "do");
            if (jobs.Count == 0) throw new BuildException(uw + ".do", "what happens when it is used: a trigger job or a list (travel/waypoint, startDialog, giveItem...)");
            var zoneSpeaker = _speaker;
            _speaker = obj.Name;
            try { foreach (var (a, k) in jobs.Select((a, k) => (a, k))) obj.OnUse.Add(TriggerJob(a, $"{uw}.do[{k}]", npcIds)); }
            finally { _speaker = zoneSpeaker; }
        }

        private static List<string> Strings(Dictionary<string, object> o, string key, string w)
            => List(o, key, w, raw: true).Select((x, i) => x as string ?? throw new BuildException($"{w}.{key}[{i}]", "expected a text")).Where(x => x.Trim().Length > 0).Select(x => x.Trim()).ToList();

        private void Facing(object entity, Dictionary<string, object> o, string w)
        {
            if (!o.ContainsKey("facing")) return;
            var zones = new Zones(_game);
            var dir = Choice(Str(o, "facing", w), zones.Directions, w + ".facing");
            if (entity.GetType().GetProperty("VisualDirection") != null) entity.SetProp("VisualDirection", zones.ParseDirection(dir));
        }

        // ================= Lookups =================

        private Blueprint Blueprint(string path, string w, string template)
        {
            // The campaign's own items (imported art) first, then the campaigns it is built on, then the game's.
            var all = new[] { _campaign }.Concat(_requires).SelectMany(c => _blueprints.Campaign(c)).Concat(_blueprints.All).ToList();
            var bp = all.FirstOrDefault(b => string.Equals(b.Path, path, StringComparison.OrdinalIgnoreCase))
                ?? all.FirstOrDefault(b => string.Equals(Path.GetFileName(b.Path), path, StringComparison.OrdinalIgnoreCase) && (template == null || b.Template == template))
                ?? throw new BuildException(w, $"no palette item '{path}' (ctool palette <filter> lists them)");
            if (template != null && bp.Template != template)
                throw new BuildException(w, $"'{path}' is a {Kind(bp.Template)}, not a {Kind(template)}");
            return bp;
        }

        /// <summary>Dialog text with the game's line breaks (\r\n, as in its own dialogs): a bare \n lays the text out wrong in
        /// the game's dialog window (lines that start halfway across).</summary>
        private static string GameText(string text) => text?.Replace("\r\n", "\n").Replace("\n", "\r\n");

        private Rendering.SpriteLibrary _sprites;

        /// <summary>A palette item's frames (columns, rows) in its sprite model; 1 x 1 when it has none.</summary>
        private Point Frames(Blueprint bp)
        {
            if (_sprites == null)
            {
                _sprites = new Rendering.SpriteLibrary(_game);
                _sprites.SetCampaigns(new[] { _campaign }.Concat(_requires));
            }
            var m = string.IsNullOrEmpty(bp.Model) ? null : _sprites.Model(bp.Model);
            return m == null ? new Point(1, 1) : new Point(m.Frames.X + 1, m.Frames.Y + 1);
        }

        /// <summary>Sets the frame an entity's sprite shows (SEA:F); false when it has no sprite aspect.</summary>
        private static bool SetFrame(object entity, Point frame)
        {
            var sprite = entity.Prop("Aspects").Items().FirstOrDefault(a =>
            {
                try { Data.Field(a.GetType(), "SEA:F"); return true; }
                catch (MissingMemberException) { return false; }
            });
            if (sprite == null) return false;
            sprite.Set("SEA:F", frame);
            return true;
        }

        private static string Kind(string template) => template == "TrT" ? "floor" : template == "WlT" ? "wall" : template == "ChT" ? "creature" : $"palette item ({template})";

        private ItemInfo Item(string text, string w)
        {
            // The campaign's own items also by their id.
            var own = CampaignItems.LibraryPath(CampaignName, text);
            var found = (CampaignAssets.IsValidId(text) ? _items.Find(own) : null) ?? _items.Resolve(text);
            if (found != null) return found;
            var byName = _items.All().Where(i => string.Equals(i.Name, text, StringComparison.OrdinalIgnoreCase)).ToList();
            if (byName.Count == 1) return byName[0];
            if (byName.Count > 1) throw new BuildException(w, $"'{text}' names {byName.Count} items: give the path, e.g. {string.Join(" or ", byName.Take(3).Select(i => i.Path))}");
            throw new BuildException(w, $"no item '{text}' (give its file path, code or exact name; ctool items <filter> lists them)");
        }

        private static string VarPath(string v, string w)
        {
            v = v.Trim();
            if (!v.StartsWith("context.", StringComparison.Ordinal)) v = "context." + v;
            if (v.Length <= "context.".Length || v.Any(char.IsWhiteSpace)) throw new BuildException(w, $"variable '{v}': one word after context.");
            return v;
        }

        private static string Choice(string value, IEnumerable<string> options, string w)
            => options.FirstOrDefault(o => string.Equals(o, value, StringComparison.OrdinalIgnoreCase) || string.Equals(o, value.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
               ?? throw new BuildException(w, $"'{value}': one of {string.Join(", ", options)}");

        // ================= JSON helpers =================

        private static void Known(Dictionary<string, object> o, string w, params string[] keys)
        {
            var unknown = o.Keys.Where(k => !keys.Contains(k)).ToList();
            if (unknown.Count > 0) throw new BuildException(w, $"unknown key{(unknown.Count > 1 ? "s" : "")} {string.Join(", ", unknown)}; known here: {string.Join(", ", keys)}");
        }

        private static Dictionary<string, object> Obj(object o, string w)
            => o as Dictionary<string, object> ?? throw new BuildException(w, "expected an object { ... }");

        private static List<Dictionary<string, object>> List(Dictionary<string, object> o, string key, string w)
            => List(o, key, w, raw: true).Select((x, i) => Obj(x, $"{w}.{key}[{i}]")).ToList();

        private static List<object> List(Dictionary<string, object> o, string key, string w, bool raw)
        {
            if (!o.TryGetValue(key, out var v) || v == null) return new List<object>();
            return v is object[] arr ? arr.ToList() : throw new BuildException($"{w}.{key}", "expected a list [ ... ]");
        }

        /// <summary>Actions or jobs: a list of objects, or one object.</summary>
        private static List<Dictionary<string, object>> Items(Dictionary<string, object> o, string key)
            => !o.TryGetValue(key, out var v) || v == null ? new List<Dictionary<string, object>>()
                : v is object[] arr ? arr.Select((x, i) => Obj(x, $"{key}[{i}]")).ToList() : new List<Dictionary<string, object>> { Obj(v, key) };

        private static string Str(Dictionary<string, object> o, string key, string w, string fallback = null)
        {
            if (!o.TryGetValue(key, out var v) || v == null)
                return fallback ?? throw new BuildException(w, $"\"{key}\" is missing");
            return v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static string Id(Dictionary<string, object> o, string key, string w)
        {
            var id = Str(o, key, w);
            if (!CampaignAssets.IsValidId(id)) throw new BuildException($"{w}.{key}", $"'{id}': letters, digits, _ and - only");
            return id;
        }

        private static int Int(Dictionary<string, object> o, string key, string w, int fallback)
            => o.TryGetValue(key, out var v) && v != null ? ToInt(v, $"{w}.{key}") : fallback;

        private static int ToInt(object v, string w)
        {
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
            catch (Exception) { throw new BuildException(w, $"'{v}' is not a whole number"); }
        }

        private static bool Bool(Dictionary<string, object> o, string key, string w, bool fallback)
            => !o.TryGetValue(key, out var v) || v == null ? fallback : v is bool b ? b : throw new BuildException($"{w}.{key}", "expected true or false");

        private static (int, int) Pair(object o, string w)
        {
            if (o is object[] a && a.Length == 2) return (ToInt(a[0], w), ToInt(a[1], w));
            throw new BuildException(w, "expected [x, y]");
        }

        private static Vector3 At(Dictionary<string, object> o, string w, int width, int height)
        {
            if (!o.ContainsKey("at")) throw new BuildException(w, "\"at\": [x, y] is missing");
            var (x, y) = Pair(o["at"], w + ".at");
            if (x < 0 || y < 0 || x >= width || y >= height) throw new BuildException(w + ".at", $"{x},{y} is outside the zone ({width}x{height})");
            return new Vector3(x, y, 0);
        }

        private static (int X, int Y, int W, int H) RectBox(Dictionary<string, object> o, string w, int width, int height)
        {
            if (!(o.TryGetValue("rect", out var r) && r is object[] a && a.Length == 4)) throw new BuildException(w, "\"rect\": [x, y, width, height] is missing");
            var box = (ToInt(a[0], w), ToInt(a[1], w), ToInt(a[2], w), ToInt(a[3], w));
            if (box.Item3 < 1 || box.Item4 < 1 || box.Item1 < 0 || box.Item2 < 0 || box.Item1 + box.Item3 > width || box.Item2 + box.Item4 > height)
                throw new BuildException(w + ".rect", $"[{box.Item1}, {box.Item2}, {box.Item3}, {box.Item4}] isn't inside the zone ({width}x{height})");
            return box;
        }

        private static IEnumerable<(int, int)> Rect(Dictionary<string, object> o, string w, int width, int height, bool outline)
        {
            var r = RectBox(o, w, width, height);
            for (int y = r.Y; y < r.Y + r.H; y++)
                for (int x = r.X; x < r.X + r.W; x++)
                    if (!outline || x == r.X || y == r.Y || x == r.X + r.W - 1 || y == r.Y + r.H - 1)
                        yield return (x, y);
        }

        private static IEnumerable<(int, int)> Line(object o, string w)
        {
            if (!(o is object[] a && a.Length == 2)) throw new BuildException(w, "expected [[x1, y1], [x2, y2]]");
            var (x1, y1) = Pair(a[0], w); var (x2, y2) = Pair(a[1], w);
            if (x1 != x2 && y1 != y2) throw new BuildException(w, "a wall line is straight: same x or same y at both ends");
            for (int x = Math.Min(x1, x2); x <= Math.Max(x1, x2); x++)
                for (int y = Math.Min(y1, y2); y <= Math.Max(y1, y2); y++)
                    yield return (x, y);
        }
    }
}
