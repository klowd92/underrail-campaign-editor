using System;
using System.Collections.Generic;

namespace Underrail.Campaign.Editor
{
    /// <summary>
    /// Undo and redo. Each edit records how to undo and redo itself; edits recorded between <see cref="Begin"/> and
    /// <see cref="End"/> (a paint stroke, a drag) are one step.
    /// </summary>
    internal sealed class UndoStack
    {
        private sealed class Step
        {
            public string Name;
            public readonly List<(Action Undo, Action Redo)> Actions = new List<(Action, Action)>();
        }

        private readonly List<Step> _undo = new List<Step>();
        private readonly List<Step> _redo = new List<Step>();
        private Step _group;
        private int _depth;

        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;
        public string UndoName => CanUndo ? _undo[_undo.Count - 1].Name : null;
        public string RedoName => CanRedo ? _redo[_redo.Count - 1].Name : null;

        public void Begin(string name)
        {
            if (_depth++ == 0) _group = new Step { Name = name };
        }

        public void End()
        {
            if (_depth == 0 || --_depth > 0) return;
            if (_group.Actions.Count > 0) Push(_group);
            _group = null;
        }

        /// <summary>Records an edit that has already been done.</summary>
        public void Add(string name, Action undo, Action redo)
        {
            if (_group != null)
                _group.Actions.Add((undo, redo));
            else
            {
                var step = new Step { Name = name };
                step.Actions.Add((undo, redo));
                Push(step);
            }
        }

        public void Undo()
        {
            if (!CanUndo) return;
            var step = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            for (int i = step.Actions.Count - 1; i >= 0; i--) step.Actions[i].Undo();
            _redo.Add(step);
        }

        public void Redo()
        {
            if (!CanRedo) return;
            var step = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            foreach (var a in step.Actions) a.Redo();
            _undo.Add(step);
        }

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
            _group = null;
            _depth = 0;
        }

        private void Push(Step step)
        {
            _undo.Add(step);
            _redo.Clear();
            if (_undo.Count > 500) _undo.RemoveAt(0);
        }
    }
}
