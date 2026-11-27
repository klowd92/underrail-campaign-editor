using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// An area's light (aud: MinimalLightning, MaximalLightning, StartingLightning, XNA colors). The game lights each tile
    /// with the starting light plus the light sources over it, each channel kept between the minimum and the maximum, and
    /// multiplies the sprites by it.
    /// </summary>
    public static class Light
    {
        public static readonly string[] Properties = { "MinimalLightning", "MaximalLightning", "StartingLightning" };

        public static string Format(object color)
        {
            var c = (Color)color;
            return $"{c.R} {c.G} {c.B}";
        }

        public static Color Make(IList<int> rgb)
        {
            if (rgb.Count != 3 || rgb.Any(v => v < 0 || v > 255)) throw new ArgumentException("three numbers 0 to 255 (red, green, blue)");
            return new Color(rgb[0], rgb[1], rgb[2], 255);
        }

        /// <summary>
        /// Computes and stores every tile's light (T1:CL, marked valid by T1:LIV), as the game's own zones are saved. A tile
        /// saved without it stays black in the game until a light source near the player recomputes it: a new zone looked
        /// like a fog of war that only lifts where the player walks. <paramref name="force"/> recomputes valid tiles too
        /// (after the area's light changed). Returns the number of tiles computed.
        /// </summary>
        public static int Bake(object area, bool force)
        {
            var size = area.Prop("Size");
            int w = size.Get<int>("W"), h = size.Get<int>("H");
            var at = area.GetType().GetProperties().Single(p => p.GetIndexParameters().Length == 2).GetGetMethod();
            Color min = (Color)area.Prop("MinimalLightning"), max = (Color)area.Prop("MaximalLightning"), start = (Color)area.Prop("StartingLightning");
            int n = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var tile = GameRuntime.Invoke(at, area, x, y);
                    if (tile == null) continue;
                    bool valid = (bool)tile.Get("T1:LIV");
                    if (valid && !force) continue;
                    var lights = tile.Get("T1:LS") as System.Collections.ICollection;
                    if (lights == null || lights.Count == 0)
                    {
                        // The game's formula (aac) with no light sources: the starting light, kept between min and max.
                        tile.Set("T1:CL", Clamp(start, min, max));
                        tile.Set("T1:LIV", true);
                        n++;
                        continue;
                    }
                    // Light sources on the tile: the game's own lazy computation. Offline it can fail (a tile of a game
                    // zone not deployed into a playfield); then the tile keeps what it had.
                    var old = tile.Get("T1:CL");
                    try { tile.Set("T1:LIV", false); tile.Prop("Lightning"); n++; }
                    catch (Exception) { tile.Set("T1:CL", old); tile.Set("T1:LIV", valid); }
                }
            return n;
        }

        private static Color Clamp(Color c, Color min, Color max) => new Color(
            Math.Min(Math.Max(c.R, min.R), max.R), Math.Min(Math.Max(c.G, min.G), max.G), Math.Min(Math.Max(c.B, min.B), max.B));

        /// <summary>Sets the area's light; null leaves that one as it is.</summary>
        public static void Set(object area, Color? min, Color? max, Color? start)
        {
            if (min.HasValue) area.SetProp("MinimalLightning", min.Value);
            if (max.HasValue) area.SetProp("MaximalLightning", max.Value);
            if (start.HasValue) area.SetProp("StartingLightning", start.Value);
        }
    }
}
