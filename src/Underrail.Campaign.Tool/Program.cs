using System;
using System.Linq;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    internal static class Program
    {
        private const string Usage = @"ctool: builds Underrail campaign content with the game's own code.

  ctool explore <zone.uz> [<layer.uzl>]     print a zone and its layer as the game loads them
  ctool sample <outDir>                     build the sample campaign (a new zone off Core City, one NPC, one dialog)
  ctool render <zone.uz> [<layer.uzl>] <out.png> [area] [--editor] [--no-overlays]
                                            draw an area as the game does (triggers green/yellow, waypoints blue, creatures red)
  ctool cells <zone.uz> [<layer.uzl>] [area] [--story] [--save <save folder>] [--tile x,y]... [--from x,y|waypoint]
                                            ASCII map of an area (default 0) by the game's walking rules; --story: what the
                                            game's story layers (<zone>_l2...) block; --save: the zone as that save has it;
                                            --tile: what is on a tile and why it blocks; --from: paths to the exits
  ctool bindings                            check every link into the game's code (after a game update)
  ctool import <campaign folder> <manifest.json>  palette items from pictures (ART-GUIDE.md), previews\<id>.png beside the manifest
  ctool export-texture <file.xnb> <out.png>  a game texture as a PNG
  ctool check <campaign folder> [zone...] [--requires <folder>]...   the editor's zone check: the campaign's zones, or the
                                            named zones (game or campaign); --requires: campaigns this one is built on

Building a campaign from a description (AGENT-GUIDE.md):
  ctool build <campaign folder> <campaign.json> [--requires <campaign folder>]...   build it, then the package check
  ctool palette [filter] [--kind floor|wall|object|door|container|creature] [--campaign <folder>]  palette items to place
  ctool preview <palette path> <out.png> [--campaign <folder>]                       what one looks like
  ctool characters [filter] [--zones]  game characters to make NPCs from: definitions, prototypes\ (unique NPCs such as
                                 Azif, Six); --zones adds zones\<zone>\<id>, people placed only in a zone (half a minute)
  ctool items [filter] [--campaign <folder>]   items: name, code, path (a campaign's own first)
  ctool item <path|code|name> [--campaign <folder>]   one item's numbers in words (to make a new one ""like"" it)
  ctool effects [filter] [--all] what equipping an item does: effect kinds, their numbers, the game's uses in its words
  ctool abilities [filter] [--all]  abilities items grant (weapons' special attacks, uses); --all: creatures' too
  ctool hit-effects              on-hit effect names (with weapons that have them), damage types, impact speeds
  ctool stores [name]            stores, or one store in words
  ctool zones [filter]           zones (with waypoints when filtered), to connect exits
  ctool dialogs [name|filter]    dialogs, or one dialog as a tree
  ctool factions                 faction ids
  ctool names                    skills, attributes, genders, facings, comparisons, loot categories the description accepts
  ctool pack <campaign folder> <out.zip> [--requires <folder>]...   package for players
  ctool manifest <campaign folder> [--requires <folder>]...   write or complete its mod.json (UnderRailWorks loads it by it)

The game folder: UNDERRAIL_DIR, else Steam (all libraries), else GOG; `ctool where` shows it. Paths are Windows paths.";

        private static int Main(string[] args)
        {
            if (args.Length == 0) { Console.WriteLine(Usage); return 1; }
            if (args[0] == "where")
            {
                // Before loading the game: where it was found, and every place looked at.
                var found = GameLocator.Find();
                Console.WriteLine("game: " + (found ?? "not found (set UNDERRAIL_DIR)"));
                if (found != null)
                    Console.WriteLine("code: " + System.IO.Path.GetFileName(GameLocator.GameExe(found)) + (GameLocator.HasWorks(found) ? " (UnderRailWorks is installed)" : ""));
                Console.WriteLine("Steam libraries: " + string.Join("; ", GameLocator.SteamLibraries().DefaultIfEmpty("none")));
                foreach (var c in GameLocator.Candidates().Where(c => !string.IsNullOrEmpty(c)))
                    Console.WriteLine($"  {(GameLocator.IsGameDirectory(c) ? "found " : "      ")} {c}");
                return 0;
            }
            try
            {
                var game = GameRuntime.Load(GameRuntime.LocateGame());
                switch (args[0])
                {
                    case "explore":
                        Explore.Run(game, args[1], args.Length > 2 ? args[2] : null);
                        return 0;
                    case "sample":
                        SampleCampaign.Build(game, args[1]);
                        return 0;
                    case "manifest":
                    {
                        // ctool manifest <campaign folder> [--requires <campaign folder>]...: writes or completes its mod.json
                        // (UnderRailWorks loads the campaign as a mod by it); keys already there are kept.
                        var requires = args.Select((a, i) => (a, i)).Where(x => x.a == "--requires" && x.i + 1 < args.Length).Select(x => args[x.i + 1]).ToList();
                        var file = CampaignManifest.Ensure(args[1], requires);
                        foreach (var p in CampaignManifest.Problems(args[1])) Console.WriteLine("ERROR mod.json: " + p);
                        Console.WriteLine(System.IO.File.ReadAllText(file).TrimEnd());
                        return CampaignManifest.Problems(args[1]).Count == 0 ? 0 : 1;
                    }
                    case "render":
                        Render.Run(game, args.Skip(1).ToArray());
                        return 0;
                    case "edit-test":
                        EditTest.Run(game, args[1]);
                        return 0;
                    case "doc-test":
                        DocTest.Run(game, args[1]);
                        NewZoneTest.Run(game, args[1]);
                        ZoneCheckTest.Run(game, args[1]);
                        return Environment.ExitCode;
                    case "preview-test":
                        PreviewTest.Run(game, args[1]);
                        return 0;
                    case "cells":
                        Cells.Run(game, args);
                        return 0;
                    case "asset-test":
                        AssetTest.Run(game, args[1]);
                        return Environment.ExitCode;
                    case "ingame-test":
                        InGameTest.Run(game, args[1], args[2], args[3], args.Length > 4 ? int.Parse(args[4]) : 4);
                        return 0;
                    case "export-texture":
                    {
                        var (w, h, px) = Underrail.Campaign.Core.Rendering.Xnb.ReadTexture(args[1]);
                        var t = new Underrail.Campaign.Core.Rendering.Texture { Width = w, Height = h, Pixels = px.Select(c => c.PackedValue).ToArray() };
                        CampaignAssets.SavePng(t, new Microsoft.Xna.Framework.Rectangle(0, 0, w, h), args[2]);
                        return 0;
                    }
                    case "floor-map":
                        FloorMap.Run(game, args[1], int.Parse(args[2]), int.Parse(args[3]), args[4], args.Length > 5 ? float.Parse(args[5], System.Globalization.CultureInfo.InvariantCulture) : 0.5f, args.Length > 6 ? args[6] : null);
                        return 0;
                    case "build": return AgentCommands.Build(game, args);
                    case "build-test":
                        BuildTest.Run(game, args[1], args[2], args[3]);
                        return Environment.ExitCode;
                    case "palette": AgentCommands.Palette(game, args); return 0;
                    case "characters": AgentCommands.Characters(game, args); return 0;
                    case "items": AgentCommands.ItemList(game, args); return 0;
                    case "item": return AgentCommands.ItemShow(game, args);
                    case "hit-effects": AgentCommands.HitEffects(game); return 0;
                    case "effects": AgentCommands.Effects(game, args); return 0;
                    case "abilities": AgentCommands.Abilities(game, args); return 0;
                    case "item-test":
                        ItemTest.Run(game, args[1]);
                        return Environment.ExitCode;
                    case "stores": AgentCommands.Stores(game, args); return 0;
                    case "zones": AgentCommands.ZoneList(game, args); return 0;
                    case "dialogs": AgentCommands.Dialogs(game, args); return 0;
                    case "factions": AgentCommands.Factions(game); return 0;
                    case "names": AgentCommands.Names(game); return 0;
                    case "preview": return AgentCommands.Preview(game, args);
                    case "object-test":
                        ObjectTest.Run(game, args[1]);
                        return Environment.ExitCode;
                    case "store-test":
                        StoreTest.Run(game, args[1]);
                        return Environment.ExitCode;
                    case "pack-test":
                        PackTest.Run(game, args[1], args[2], args.Length > 3 ? args[3] : System.IO.Path.GetFullPath(@"BepInEx\plugins\UnderrailCampaign\Underrail.Campaign.Plugin.dll"));
                        return Environment.ExitCode;
                    case "pack":
                    {
                        // ctool pack <campaign folder> <out.zip> [--requires <campaign folder>]... [--force] [--plugin <dll>]
                        var requires = args.Select((a, i) => (a, i)).Where(x => x.a == "--requires" && x.i + 1 < args.Length).Select(x => args[x.i + 1]).ToList();
                        var package = new CampaignPackage(game, args[1], requires);
                        var issues = package.Check();
                        foreach (var i in issues) Console.WriteLine(i);
                        int errors = issues.Count(i => i.Severity == Severity.Error);
                        Console.WriteLine($"{errors} errors, {issues.Count(i => i.Severity == Severity.Warning)} warnings");
                        bool force = args.Contains("--force");
                        if (errors > 0 && !force) { Console.WriteLine("not packaged: fix the errors (or --force)"); return 1; }
                        int pi = Array.IndexOf(args, "--plugin");
                        var plugin = pi > 0 && pi + 1 < args.Length ? args[pi + 1] : System.IO.Path.GetFullPath(@"BepInEx\plugins\UnderrailCampaign\Underrail.Campaign.Plugin.dll");
                        package.Write(args[2], plugin);
                        Console.WriteLine($"packaged {args[2]} ({new System.IO.FileInfo(args[2]).Length / 1024} KB)");
                        return 0;
                    }
                    case "gear-test":
                        GearTest.Run(game, args[1]);
                        return Environment.ExitCode;
                    case "give-test":
                        GiveTest.Run(game, args[1]);
                        return Environment.ExitCode;
                    case "tree":
                        Tree.Run(game, args[1], args[2], args[3], args.Length > 4 ? int.Parse(args[4]) : 0);
                        return 0;
                    case "aspects":
                        Aspects.Run(game, args[1], args.Length > 2 ? args[2] : null);
                        return 0;
                    case "npc-ingame":
                        NpcInGame.Prepare(game, args[1], args[2], args[3], int.Parse(args[4]), int.Parse(args[5]), args.Length > 6 ? args[6] : "qt_room");
                        return 0;
                    case "quest-ingame":
                        QuestTest.PrepareInGame(game, args[1], args[2], args[3]);
                        return 0;
                    case "works-test":
                        // ctool works-test <folder with UnderRailWorks.dll and FNA.dll> <CampaignRuntime.dll>
                        WorksRuntimeTest.Run(game, args[1], args[2]);
                        return Environment.ExitCode;
                    case "quest-test":
                        QuestTest.Run(game, args[1]);
                        return Environment.ExitCode;
                    case "trigger-test":
                        TriggerTest.Run(game, args[1]);
                        return Environment.ExitCode;
                    case "dialog-test":
                        DialogTest.Run(game, args[1]);
                        return Environment.ExitCode;
                    case "npc-test":
                        NpcTest.Run(game, args[1]);
                        return Environment.ExitCode;
                    case "bindings":
                    {
                        // After a game update: which links into the game's code still resolve (README: After a game update).
                        var results = GameBindings.Check(game);
                        foreach (var r in results)
                            Console.WriteLine(r.Ok ? $"ok   {r.Link}" : $"FAIL {r.Link}\n     {r.Error}\n     look at: {r.Where}");
                        Console.WriteLine($"{results.Count(r => r.Ok)} of {results.Count} links work");
                        return results.All(r => r.Ok) ? 0 : 3;
                    }
                    case "import":
                        return Import.Run(game, args[1], args[2]);
                    case "check":
                        return Check.Run(game, args[1], args.Skip(2).ToArray());
                    default:
                        Console.WriteLine(Usage);
                        return 1;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 2;
            }
        }
    }
}
