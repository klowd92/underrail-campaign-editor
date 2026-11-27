using System;
using System.IO;
using System.Linq;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Tool
{
    /// <summary>Previews of NPC blueprints (built by their template, drawn standing): how many work, and a contact sheet.</summary>
    internal static class PreviewTest
    {
        public static void Run(GameRuntime game, string output)
        {
            var blueprints = new Blueprints(game);
            var renderer = new ZoneRenderer(game, new SpriteLibrary(game));
            var npcs = blueprints.All.Where(b => b.Template == "ChT").ToList();
            var sheet = new Canvas(10 * 110, 4 * 130, 0xFF101216);
            int ok = 0, failed = 0, i = 0;
            foreach (var bp in npcs)
            {
                try
                {
                    var preview = renderer.Preview(blueprints.Create(bp));
                    if (preview == null)
                    {
                        failed++;
                        if (failed <= 12)
                        {
                            var e = blueprints.Create(bp);
                            var cea = e.Prop("Aspects").Items().FirstOrDefault(a => game.TypeForTag("CEA").IsInstanceOfType(a));
                            Console.WriteLine($"  no picture: {bp.Path}  model '{cea?.Get("CEA:M")}'");
                        }
                        continue;
                    }
                    ok++;
                    if (i < 40)
                    {
                        var (tex, src) = preview.Value;
                        sheet.Draw(tex, src, new Microsoft.Xna.Framework.Rectangle((i % 10) * 110, (i / 10) * 130, src.Width, src.Height), 255, 255, 255, 255, sheet.Bounds);
                        i++;
                    }
                }
                catch (Exception ex) { failed++; if (failed < 4) Console.WriteLine($"{bp.Path}: {ex.GetType().Name}: {ex.Message}"); }
            }
            sheet.SavePng(output);
            Console.WriteLine($"NPC previews: {ok} of {npcs.Count} ({failed} without a picture)");
        }
    }
}
