using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// Builds a dialog (.udlg, tag DM) from code. The model, with the original field names from legacy deserializers:
    /// <code>
    /// DM  dialog          name, description, start element, languages, actors (NPC, "player"), next element index
    /// J   start junction  next steps: the NPC lines that can open the dialog (first one whose condition holds)
    /// Q   NPC line        texts per language, condition, actions, next steps (more NPC lines) or player answers
    /// A3  player answer   texts, condition, actions, next steps (NPC lines); no next step ends the dialog
    /// </code>
    /// An NPC line with empty text and answers is a menu: the answers show under the previous line.
    /// Linking back to an earlier node is a loop ("goto").
    /// </summary>
    public sealed class DialogBuilder
    {
        private const string Language = "English";

        private readonly GameRuntime _game;
        private readonly object _dialog;
        private readonly object _npcActor;
        private readonly object _playerActor;
        private int _nextIndex = 1;

        /// <param name="name">The dialog's path below data\Dialogs without extension, e.g. <c>campaign\ce_prospector</c>.
        /// NPCs refer to it by this path (dialog aspect LCAEA:DM).</param>
        /// <param name="npcActor">The NPC's actor name in the dialog (the game uses the character id).</param>
        public DialogBuilder(GameRuntime game, string name, string npcActor)
        {
            _game = game;
            _dialog = Activator.CreateInstance(game.TypeForTag("DM"), name);
            var actorType = game.TypeForTag("A4");
            _npcActor = Activator.CreateInstance(actorType, npcActor);
            _playerActor = Activator.CreateInstance(actorType, "player");
            ListField(_dialog, typeof(List<>).MakeGenericType(actorType)).Add(_npcActor);
            ListField(_dialog, typeof(List<>).MakeGenericType(actorType)).Add(_playerActor);
            _dialog.Set("DM:IC", false);
            _dialog.Set("DM:P", true);

            Start = new Node(this, Activator.CreateInstance(game.TypeForTag("J"), "Start"));
            _dialog.Set("DM:SE", Start.Element);
        }

        /// <summary>The start junction: add the opening NPC lines with <see cref="Node.Then"/>, most specific condition first.</summary>
        public Node Start { get; }

        /// <summary>An NPC line. Empty text makes it a menu for the answers added to it.</summary>
        public Node Npc(string text)
        {
            var q = Activator.CreateInstance(_game.TypeForTag("Q"), Label(text));
            q.Set("Q:Q", _npcActor);
            q.Set("Q:A", _playerActor);
            return Statement(q, text);
        }

        internal Node Answer(string text) => Statement(Activator.CreateInstance(_game.TypeForTag("A3"), Label(text)), text);

        /// <summary>Condition: the bool game variable at <paramref name="path"/> (e.g. <c>context.x_met</c>) equals <paramref name="value"/>.
        /// A variable that was never set counts as false.</summary>
        public object BoolIs(string path, bool value)
        {
            var c = Activator.CreateInstance(_game.TypeForTag("BC"));
            c.Set("CIC:P", path);
            c.Set("CIC:AD", true); // allow defaulting: unset reads as false
            c.Set("BC:V", value);
            return c;
        }

        /// <summary>Action: set the bool game variable at <paramref name="path"/>.</summary>
        public object SetBool(string path, bool value)
        {
            var a = Activator.CreateInstance(_game.TypeForTag("SBFV"));
            a.Set("BA:N", Guid.NewGuid().ToString());
            a.Set("SFVA:P", path);
            a.Set("SBFV:V", value);
            return a;
        }

        /// <summary>Finishes the dialog object (next element index) and returns it.</summary>
        public object Build()
        {
            _dialog.Set("DM:C", _nextIndex);
            return _dialog;
        }

        // Uncompressed: the game reads dialogs with DeserializeFromBinaryFile (all 1041 of its dialogs are plain).
        public void Write(string path) => _game.Write(path, "DM", Build(), compressed: false);

        private Node Statement(object element, string text)
        {
            ((IDictionary)FieldOfType(element.GetType(), typeof(Dictionary<string, string>)).GetValue(element))[Language] = text;
            element.Set("SE:I", _nextIndex++);
            return new Node(this, element);
        }

        // The editor named elements "<text> (<guid>)"; names are only labels.
        private static string Label(string text) => $"{(text.Length > 40 ? text.Substring(0, 40) : text)} ({Guid.NewGuid()})";

        private static IList ListField(object obj, Type listType) => (IList)FieldOfType(obj.GetType(), listType).GetValue(obj);

        /// <summary>The single instance field of exactly <paramref name="fieldType"/> declared in <paramref name="type"/> or its bases.</summary>
        internal static FieldInfo FieldOfType(Type type, Type fieldType)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var fields = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    .Where(f => f.FieldType == fieldType).ToList();
                if (fields.Count == 1)
                    return fields[0];
                if (fields.Count > 1)
                    throw new AmbiguousMatchException($"{t.Name} has {fields.Count} fields of type {fieldType.Name}");
            }
            throw new MissingFieldException(type.Name, fieldType.Name);
        }

        public sealed class Node
        {
            private readonly DialogBuilder _owner;

            internal Node(DialogBuilder owner, object element)
            {
                _owner = owner;
                Element = element;
            }

            /// <summary>The game object (J, Q or A3).</summary>
            public object Element { get; }

            /// <summary>Adds next steps (NPC lines). Returns this node.</summary>
            public Node Then(params Node[] next)
            {
                // _PossibleNextSteps: Collection<element base> on the element base class (tag CE).
                var baseType = _owner._game.TypeForTag("CE");
                var steps = (IList)FieldOfType(Element.GetType(), typeof(System.Collections.ObjectModel.Collection<>).MakeGenericType(baseType)).GetValue(Element);
                foreach (var n in next)
                    steps.Add(n.Element);
                return this;
            }

            /// <summary>Adds a player answer to this NPC line and returns the answer.</summary>
            public Node Answer(string text)
            {
                var answer = _owner.Answer(text);
                ((IList)Element.Prop("PossibleAnswers")).Add(answer.Element);
                return answer;
            }

            /// <summary>Sets the condition that must hold for this node to be offered (CE:CC).</summary>
            public Node When(object condition)
            {
                Element.Set("CE:CC", condition);
                return this;
            }

            /// <summary>Adds an action run when this node is shown or chosen (_ResultingActions).</summary>
            public Node Do(object action)
            {
                var actions = (IList)FieldOfType(Element.GetType(), typeof(System.Collections.ObjectModel.Collection<>).MakeGenericType(_owner._game.TypeForTag("BA"))).GetValue(Element);
                actions.Add(action);
                return this;
            }
        }
    }
}
