using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Underrail.Campaign.Core
{
    public enum DialogNodeKind { Start, Npc, Answer }

    /// <summary>A step of a dialog: the start, an NPC line (Q) or a player answer (A3), over the game's element object.</summary>
    public sealed class DialogNode
    {
        internal DialogNode(DialogDocument doc, object element) { Document = doc; Element = element; }

        public DialogDocument Document { get; }
        public object Element { get; }

        public DialogNodeKind Kind => Document.KindOf(Element);

        /// <summary>The English text ("" for a menu: an NPC line with answers only). Start has none.</summary>
        public string Text
        {
            get => Kind == DialogNodeKind.Start ? null : Document.Texts(Element).TryGetValue(DialogDocument.Language, out var t) ? t : "";
            set { if (Kind != DialogNodeKind.Start) Document.Texts(Element)[DialogDocument.Language] = value ?? ""; }
        }

        /// <summary>When it is offered (CE:CC); null: always.</summary>
        public object Condition { get => Element.Get("CE:CC"); set => Element.Set("CE:CC", value); }

        /// <summary>What happens when it is shown or chosen (_ResultingActions).</summary>
        public IList Actions => Kind == DialogNodeKind.Start ? null : Document.ActionList(Element);

        /// <summary>The NPC lines that may follow (the first whose condition holds is shown).</summary>
        public List<DialogNode> Next => Document.NextList(Element).Cast<object>().Select(Document.NodeOf).ToList();

        /// <summary>The player's answers to an NPC line.</summary>
        public List<DialogNode> Answers => Kind == DialogNodeKind.Npc ? ((IList)Element.Prop("PossibleAnswers")).Cast<object>().Select(Document.NodeOf).ToList() : new List<DialogNode>();

        public string Title => Kind == DialogNodeKind.Start ? "Start" : string.IsNullOrEmpty(Text) ? (Kind == DialogNodeKind.Npc ? "(menu: answers only)" : "(empty answer)") : Text;
        public override string ToString() => Title;
    }

    /// <summary>
    /// A dialog (.udlg, tag DM) for editing: its steps as <see cref="DialogNode"/>s over the game's own objects, so everything
    /// the editor doesn't know (other conditions, actions, jobs, other languages) is kept as it is. See <see cref="DialogBuilder"/>
    /// for the model. Conditions and actions: <see cref="DialogLogic"/>.
    /// </summary>
    public sealed class DialogDocument
    {
        public const string Language = "English";

        private readonly GameRuntime _game;
        private readonly Dictionary<object, DialogNode> _nodes = new Dictionary<object, DialogNode>();

        private DialogDocument(GameRuntime game, object dialog)
        {
            _game = game;
            Dialog = dialog;
            Logic = new DialogLogic(game);
        }

        public object Dialog { get; }
        public DialogLogic Logic { get; }
        public DialogNode Start => NodeOf(Dialog.Get("DM:SE"));
        /// <summary>The dialog's name: its path below data\Dialogs without extension (NPCs name it in their dialog aspect).</summary>
        public string Name => (string)Dialog.Get("DM:DN") ?? "";

        public static DialogDocument Open(GameRuntime game, string file) => new DialogDocument(game, game.Read(file, "DM"));

        /// <summary>A new dialog with a start and one NPC line, for the NPC whose character id is <paramref name="npcId"/>.</summary>
        public static DialogDocument New(GameRuntime game, string name, string npcId, string firstLine)
        {
            var b = new DialogBuilder(game, name, npcId);
            b.Start.Then(b.Npc(firstLine));
            return new DialogDocument(game, b.Build());
        }

        /// <summary>Every step reachable from the start, in reading order.</summary>
        public List<DialogNode> Nodes()
        {
            var seen = new List<DialogNode>();
            var set = new HashSet<object>();
            void Walk(DialogNode n)
            {
                if (!set.Add(n.Element)) return;
                seen.Add(n);
                foreach (var a in n.Answers) Walk(a);
                foreach (var x in n.Next) Walk(x);
            }
            Walk(Start);
            return seen;
        }

        // ----- Editing -----

        /// <summary>A new NPC line (not linked yet), spoken by the dialog's NPC to the player.</summary>
        public DialogNode NewNpcLine(string text)
        {
            var q = Activator.CreateInstance(_game.TypeForTag("Q"), Label(text));
            var actors = Actors();
            q.Set("Q:Q", actors.FirstOrDefault(a => ActorName(a) != "player") ?? actors.First());
            q.Set("Q:A", actors.FirstOrDefault(a => ActorName(a) == "player") ?? actors.Last());
            return Statement(q, text);
        }

        /// <summary>A new player answer (not linked yet).</summary>
        public DialogNode NewAnswer(string text) => Statement(Activator.CreateInstance(_game.TypeForTag("A3"), Label(text)), text);

        /// <summary>Links <paramref name="to"/> after <paramref name="from"/>: an answer under an NPC line, otherwise a next step.</summary>
        public void Link(DialogNode from, DialogNode to)
        {
            if (to.Kind == DialogNodeKind.Start) throw new InvalidOperationException("Nothing can lead back to the start.");
            if (to.Kind == DialogNodeKind.Answer)
            {
                if (from.Kind != DialogNodeKind.Npc) throw new InvalidOperationException("Answers follow NPC lines.");
                var answers = (IList)from.Element.Prop("PossibleAnswers");
                if (!answers.Contains(to.Element)) answers.Add(to.Element);
            }
            else
            {
                var next = NextList(from.Element);
                if (!next.Contains(to.Element)) next.Add(to.Element);
            }
        }

        public void Unlink(DialogNode from, DialogNode to)
        {
            NextList(from.Element).Remove(to.Element);
            if (from.Kind == DialogNodeKind.Npc) ((IList)from.Element.Prop("PossibleAnswers")).Remove(to.Element);
        }

        /// <summary>Moves a link up or down among its siblings (order decides which NPC line is shown first, and answer order).</summary>
        public void Move(DialogNode parent, DialogNode child, int delta)
        {
            var list = child.Kind == DialogNodeKind.Answer ? (IList)parent.Element.Prop("PossibleAnswers") : NextList(parent.Element);
            int i = list.IndexOf(child.Element), j = i + delta;
            if (i < 0 || j < 0 || j >= list.Count) return;
            list.RemoveAt(i);
            list.Insert(j, child.Element);
        }

        /// <summary>Removes a step from everything that links to it (it disappears; what only it led to becomes unreachable).</summary>
        public void Remove(DialogNode node)
        {
            if (node.Kind == DialogNodeKind.Start) return;
            foreach (var n in Nodes())
                Unlink(n, node);
        }

        /// <summary>The steps that link to <paramref name="node"/>.</summary>
        public List<DialogNode> Parents(DialogNode node)
            => Nodes().Where(n => n.Next.Any(x => x.Element == node.Element) || n.Answers.Any(x => x.Element == node.Element)).ToList();

        public void Save(string file)
        {
            int max = Nodes().Where(n => n.Kind != DialogNodeKind.Start).Select(n => Convert.ToInt32(n.Element.Get("SE:I"), CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
            Dialog.Set("DM:C", Math.Max(max + 1, Convert.ToInt32(Dialog.Get("DM:C"), CultureInfo.InvariantCulture)));
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var temp = file + ".tmp";
            _game.Write(temp, "DM", Dialog, compressed: false); // the game reads dialogs uncompressed only
            _game.Read(temp, "DM");
            if (File.Exists(file)) File.Delete(file);
            File.Move(temp, file);
        }

        /// <summary>Renames the dialog (its path below data\Dialogs), e.g. when a game dialog is saved as a new one.</summary>
        public void Rename(string name) => Dialog.Set("DM:DN", name);

        // ----- Internals -----

        internal DialogNode NodeOf(object element)
        {
            if (!_nodes.TryGetValue(element, out var n)) _nodes[element] = n = new DialogNode(this, element);
            return n;
        }

        internal DialogNodeKind KindOf(object element)
            => _game.TypeForTag("Q").IsInstanceOfType(element) ? DialogNodeKind.Npc
                : _game.TypeForTag("A3").IsInstanceOfType(element) ? DialogNodeKind.Answer : DialogNodeKind.Start;

        internal IDictionary<string, string> Texts(object element)
            => (IDictionary<string, string>)DialogBuilder.FieldOfType(element.GetType(), typeof(Dictionary<string, string>)).GetValue(element);

        internal IList NextList(object element)
            => (IList)DialogBuilder.FieldOfType(element.GetType(), typeof(Collection<>).MakeGenericType(_game.TypeForTag("CE"))).GetValue(element);

        internal IList ActionList(object element)
            => (IList)DialogBuilder.FieldOfType(element.GetType(), typeof(Collection<>).MakeGenericType(_game.TypeForTag("BA"))).GetValue(element);

        private List<object> Actors()
            => ((IList)DialogBuilder.FieldOfType(Dialog.GetType(), typeof(List<>).MakeGenericType(_game.TypeForTag("A4"))).GetValue(Dialog)).Cast<object>().ToList();

        private static string ActorName(object actor)
            => actor.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(f => f.FieldType == typeof(string))
                .Select(f => f.GetValue(actor) as string).FirstOrDefault(s => s != null);

        private DialogNode Statement(object element, string text)
        {
            Texts(element)[Language] = text ?? "";
            int next = Convert.ToInt32(Dialog.Get("DM:C"), CultureInfo.InvariantCulture);
            element.Set("SE:I", next);
            Dialog.Set("DM:C", next + 1);
            return NodeOf(element);
        }

        private static string Label(string text) => $"{((text ?? "").Length > 40 ? text.Substring(0, 40) : text ?? "")} ({Guid.NewGuid()})";
    }
}
