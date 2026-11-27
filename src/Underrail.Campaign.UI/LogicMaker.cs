using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Underrail.Campaign.UI
{
    /// <summary>One kind of condition, action or job a <see cref="LogicMaker"/> offers: its label, its fields, and how to make it.</summary>
    public sealed class LogicKind
    {
        public string Label;
        /// <summary>Field names: variable, yes/no, comparison, number, count, item, quest, or a name <see cref="LogicMaker"/>'s
        /// choices provider lists (skill, attribute, gender, dialog, npc...).</summary>
        public string[] Fields;
        public Func<Func<string, string>, object> Make;
        public LogicKind(string label, string[] fields, Func<Func<string, string>, object> make) { Label = label; Fields = fields; Make = make; }
    }

    /// <summary>
    /// A picker for conditions, actions or jobs: a kind, its fields, Add. Shared by the dialog editor (conditions, actions) and
    /// the map editor (trigger conditions and jobs).
    /// </summary>
    public static class LogicMaker
    {
        public static readonly string[] Comparisons = { "=", ">", "<", ">=", "<=", "≠" };

        /// <param name="choices">Lists for choice fields (skill, attribute, gender, dialog, npc, quest); null for a free text field.</param>
        /// <param name="variables">Variable names to offer (those already used).</param>
        public static FrameworkElement Build(IList<LogicKind> kinds, Action<object> add, Func<string, IList<string>> choices,
            Func<IEnumerable<string>> variables, Action<string> status)
        {
            var panel = new StackPanel();
            var kind = new ComboBox { ItemsSource = kinds.Select(k => k.Label).ToList(), SelectedIndex = 0 };
            var fields = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            var values = new Dictionary<string, Func<string>>();
            void Build()
            {
                fields.Children.Clear();
                values.Clear();
                foreach (var f in kinds[kind.SelectedIndex].Fields)
                {
                    FrameworkElement input;
                    var list = f == "yes/no" ? new[] { "yes", "no" } : f == "comparison" ? Comparisons : choices?.Invoke(f);
                    if (f == "variable")
                    {
                        var box = new ComboBox { IsEditable = true, Width = 210, Text = "context.", ItemsSource = variables?.Invoke()?.ToList(),
                            ToolTip = "A game variable: context.<name>, saved with the game; dialogs and triggers share them. Names already used are listed." };
                        values[f] = () => box.Text.Trim();
                        input = box;
                    }
                    else if (list != null)
                    {
                        var box = new ComboBox { ItemsSource = list, SelectedIndex = 0, IsEditable = f == "dialog" || f == "quest" || f == "item" || f == "zone" || f == "faction" || f == "npc id" || f == "category", IsTextSearchEnabled = true,
                            Width = f == "yes/no" || f == "comparison" ? 64 : f == "item" ? 340 : f == "dialog" || f == "npc" || f == "quest" || f == "faction" || f == "npc id" ? 230 : 150,
                            ToolTip = f == "quest" ? "Your campaign's quests first (the Quests window), then the game's"
                                : f == "zone" ? "The zone the player is taken to (yours and the game's); then the waypoint where they arrive, e.g. Start"
                                : f == "item" ? "Type to find an item by name: name — code (file in data\\Rules\\Items)"
                                : f == "faction" ? "A faction id (the game's characters' factions; player is the player's)"
                                : f == "npc id" ? "A character id: the NPCs placed in this area are listed"
                                : f == "category" ? "What kind of items the game rolls (its item ranges): Medical, Firearms, Food, Trash..." : null };
                        if (list.Count > 200)
                        {
                            // Long lists (items): draw only the visible rows.
                            box.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
                            VirtualizingPanel.SetIsVirtualizing(box, true);
                            box.SelectedIndex = -1;
                        }
                        values[f] = () => (box.IsEditable ? box.Text : box.SelectedItem as string)?.Trim() ?? "";
                        input = box;
                    }
                    else
                    {
                        bool number = f == "number" || f == "count" || f.StartsWith("level") || f.StartsWith("chance");
                        var box = new TextBox { Width = number ? 56 : 180, Text = f.StartsWith("chance") ? "100" : f == "level to" ? "10" : number ? "1" : "",
                            ToolTip = f == "item code" ? "The item's code, as in data\\Rules\\Items (e.g. SmallMedkit)" : f == "quest" ? "The quest's name" : f };
                        values[f] = () => box.Text.Trim();
                        input = box;
                    }
                    input.Margin = new Thickness(0, 0, 6, 4);
                    fields.Children.Add(input);
                }
            }
            kind.SelectionChanged += (s, e) => Build();
            Build();
            var button = new Button { Content = "Add", Padding = new Thickness(12, 3, 12, 3), HorizontalAlignment = HorizontalAlignment.Left };
            button.Click += (s, e) =>
            {
                try
                {
                    string Get(string f) => values[f]();
                    if (values.ContainsKey("variable") && (Get("variable").Length < 2 || Get("variable").EndsWith(".") || Get("variable").Any(char.IsWhiteSpace)))
                        throw new FormatException("Name the variable, e.g. context.marta_met (one word after context.).");
                    if (values.ContainsKey("waypoint") && (Get("zone").Length == 0 || Get("waypoint").Length == 0))
                        throw new FormatException("Name the zone and the waypoint where the player arrives.");
                    if (values.ContainsKey("item") && Get("item").Length == 0)
                        throw new FormatException("Name the item (type part of its name and pick it).");
                    if (values.ContainsKey("faction") && Get("faction").Length == 0)
                        throw new FormatException("Name the faction (pick one from the list).");
                    if (values.ContainsKey("quest") && Get("quest").Length == 0)
                        throw new FormatException("Name the quest (make your own in the Quests window).");
                    add(kinds[kind.SelectedIndex].Make(Get));
                    Build();
                }
                catch (FormatException ex) { status?.Invoke("Not added: " + (ex.Message.StartsWith("Name") ? ex.Message : "numbers only in number fields.")); }
                catch (ArgumentException ex) { status?.Invoke("Not added: " + ex.Message); }
            };
            panel.Children.Add(kind);
            panel.Children.Add(fields);
            panel.Children.Add(button);
            return panel;
        }
    }
}
