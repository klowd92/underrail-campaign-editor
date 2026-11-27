using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Underrail.Campaign.UI
{
    /// <summary>Author and copyright information shown by the "?" button in every window's title bar.</summary>
    public static class About
    {
        public const string Author = "klowd92";
        public const string AuthorLinks = "github.com/klowd92 · reddit.com/u/klowd92";

        /// <summary>The running tool, e.g. "Underrail Campaign Editor" (from the program's name).</summary>
        public static string Product
        {
            get
            {
                var name = Assembly.GetEntryAssembly()?.GetName().Name ?? "Underrail Campaign Tools";
                return string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1]) ? " " + c : c.ToString()));
            }
        }

        public static string Version => (Assembly.GetEntryAssembly() ?? typeof(About).Assembly).GetName().Version.ToString(3);

        public static string Text =>
            $"{Product} {Version}\n" +
            $"Author: {Author} ({AuthorLinks})\n\n" +
            "An unofficial, fan-made tool. It is not affiliated with, endorsed by or supported by Stygian Software.\n\n" +
            "Underrail and all of its icons, portraits, artwork, text, game data, code and other resources and intellectual " +
            "property shown or used by these tools are © Stygian Software. The tools do not include any of them: they read " +
            "them from your own installation of the game at run time. Campaigns you make with them use the game's content " +
            "and need the game to be played.\n\n" +
            "The tools never change the game's own files. Back up your saves and your campaigns. Use at your own risk.";

        public static void Show(Window owner)
        {
            var close = new Button { Content = "Close", IsDefault = true, IsCancel = true, Padding = new Thickness(16, 3, 16, 3), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var text = new TextBox { Text = Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                Foreground = (Brush)owner.FindResource("Text") };
            var w = new Window
            {
                Title = "About — " + Product, Owner = owner, Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                Style = (Style)owner.FindResource("ChromeWindow"), WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel { Margin = new Thickness(18), Children = { text, close } },
            };
            close.Click += (s, e) => w.Close();
            w.ShowDialog();
        }
    }
}
