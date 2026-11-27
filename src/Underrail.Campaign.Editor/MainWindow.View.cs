using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Vector3 = Microsoft.Xna.Framework.Vector3;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Editor
{
    /// <summary>
    /// Seeing through crowded maps. The game has no drawing layers: it draws floors, then ground things, then everything else by
    /// visual priority and depth (nearer the bottom of the screen = in front), so a wall hides what stands north and west of it.
    /// The view filters hide kinds of things (floors, ground things, walls, objects, creatures), walls can be drawn see-through
    /// or cut away around the mouse, and clicking the same spot again picks the next thing down the stack. Only the editor's
    /// view changes: the zone and the game's drawing don't.
    /// </summary>
    public partial class MainWindow
    {
        private enum WallView { Solid, SeeThrough, CutAway }

        private WallView _wallView = WallView.Solid;
        private readonly HashSet<SceneKind> _hiddenKinds = new HashSet<SceneKind>();
        private (int X, int Y)? _focus;                       // cut-away centre: the tile under the mouse
        private HashSet<object> _cut = new HashSet<object>();  // walls cut away around it
        private Point? _lastClick;                             // the stack to pick through: where the last Select click was

        private const float SeeThroughOpacity = 0.3f, CutAwayOpacity = 0.15f;

        /// <summary>How the editor draws an entity under the current view filters.</summary>
        private float ViewOpacity(object entity, SceneKind kind)
        {
            if (_hiddenKinds.Contains(kind)) return 0;
            if (kind == SceneKind.Wall)
            {
                if (_wallView == WallView.SeeThrough) return SeeThroughOpacity;
                if (_wallView == WallView.CutAway && _cut.Contains(entity)) return CutAwayOpacity;
            }
            return 1;
        }

        /// <summary>Applies the view filters to the whole map.</summary>
        private void ApplyView()
        {
            UpdateViewButtons();
            if (_scene == null) return;
            _scene.Opacity = ViewOpacity;
            _cut = CutWalls();
            _scene.Draw(_scene.Canvas.Bounds);
            CopyToBitmap(_scene.Canvas.Bounds);
        }

        /// <summary>
        /// Walls in front of the focus tile, near enough to hide it: up to 8 rows nearer the bottom of the screen (a wall is
        /// about 3 tiles tall on screen) and 5 columns to either side.
        /// </summary>
        private HashSet<object> CutWalls()
        {
            var set = new HashSet<object>();
            if (_wallView != WallView.CutAway || _focus == null || _scene == null) return set;
            var (fx, fy) = _focus.Value;
            foreach (var w in _scene.EntitiesOf(SceneKind.Wall))
            {
                var l = (Vector3)w.Prop("Location");
                int ahead = (int)l.X + (int)l.Y - (fx + fy);      // rows nearer the viewer
                int side = (int)l.X - (int)l.Y - (fx - fy);       // columns left or right
                if (ahead >= 0 && ahead <= 8 && Math.Abs(side) <= 5) set.Add(w);
            }
            return set;
        }

        /// <summary>The mouse moved to another tile: in cut-away view, redraw the walls that open or close.</summary>
        private void MoveViewFocus((int X, int Y)? tile)
        {
            if (_wallView != WallView.CutAway || _scene == null || tile == _focus) return;
            _focus = tile;
            var before = _cut;
            _cut = CutWalls();
            var changed = before.Where(x => !_cut.Contains(x)).Concat(_cut.Where(x => !before.Contains(x))).ToList();
            if (changed.Count > 0) CopyToBitmap(_scene.Refresh(changed));
        }

        private void OnWallView(object sender, RoutedEventArgs e) => CycleWallView();

        /// <summary>Solid → see-through → cut away around the mouse → solid (key V).</summary>
        private void CycleWallView()
        {
            _wallView = (WallView)(((int)_wallView + 1) % 3);
            ApplyView();
            Status.Text = _wallView == WallView.Solid ? "Walls drawn as in the game."
                : _wallView == WallView.SeeThrough ? "Walls see-through: clicks go through them to what lies behind (V changes)."
                : "Walls cut away around the mouse: walls in front of the tile under it open up; clicks go through them (V changes).";
        }

        private void OnShowMenu(object sender, RoutedEventArgs e) => ShowPopup.IsOpen = true;

        private void OnShowKind(object sender, RoutedEventArgs e)
        {
            if (!(sender is CheckBox box) || !(box.Tag is string name) || !Enum.TryParse(name, out SceneKind kind)) return;
            if (box.IsChecked == true) _hiddenKinds.Remove(kind); else _hiddenKinds.Add(kind);
            ApplyView();
        }

        private void UpdateViewButtons()
        {
            WallViewButton.Content = _wallView == WallView.Solid ? "Walls" : _wallView == WallView.SeeThrough ? "See-through" : "Cut-away";
            WallViewButton.Foreground = (System.Windows.Media.Brush)FindResource(_wallView == WallView.Solid ? "Text" : "Accent");
            ShowButton.Content = _hiddenKinds.Count == 0 ? "Show" : $"Show ({5 - _hiddenKinds.Count}/5)";
            ShowButton.Foreground = (System.Windows.Media.Brush)FindResource(_hiddenKinds.Count == 0 ? "Text" : "Accent");
        }

        private object _pickNext;   // the next one down the stack, picked when the click ends without a drag
        private bool _dragMoved;

        /// <summary>
        /// What a Select click picks: a creature on the tile, else the topmost thing drawn there (anything over floors). A
        /// second click on the same spot, while something of that spot's stack is selected, picks the next one down when the
        /// button comes up without a drag (back to the top after the last): a rug under a table under a lamp can each be
        /// reached, and dragging what is selected still moves it.
        /// </summary>
        private object PickThrough(Point p)
        {
            var tile = _scene.TileAt(p.X, p.Y);
            var drawn = _scene.StackAt((int)p.X, (int)p.Y);
            var stack = Core.Entities.At(_scene.Entities, tile.X, tile.Y).Where(IsCreature)
                .Concat(drawn.Where(x => _scene.KindOf(x) != SceneKind.Floor))
                .Concat(drawn.Where(x => _scene.KindOf(x) == SceneKind.Floor))
                .Where(x => ViewOpacity(x, _scene.KindOf(x)) >= 0.5f)   // hidden and see-through things are clicked through
                .Distinct().ToList();
            bool again = _lastClick is Point last && Math.Abs(last.X - p.X) <= 4 && Math.Abs(last.Y - p.Y) <= 4;
            _lastClick = p;
            _pickNext = null;
            _dragMoved = false;
            if (stack.Count == 0) return null;
            int i = again && _selected != null ? stack.IndexOf(_selected) : -1;
            if (i < 0)
            {
                if (stack.Count > 1) Status.Text = $"{stack.Count} things here: click again to pick the one below.";
                return stack[0];
            }
            if (stack.Count > 1) _pickNext = stack[(i + 1) % stack.Count];
            return _selected;
        }

        /// <summary>The click ended: without a drag, a repeated click picks the next one down the stack.</summary>
        private void EndPick()
        {
            if (_pickNext == null) return;
            var next = _pickNext;
            _pickNext = null;
            if (_dragMoved) return;
            Select(next);
            Status.Text = "Picked the next thing down; click again for the one below.";
        }
    }
}
