using Buildwright.Core;

namespace Buildwright.Client;

internal sealed partial class BuildwrightWorkspaceDialog
{
    private string blueprintName = "", importPath = "", targetName = "", resizeAmount = "1", opacity;
    private readonly string[] offsets = ["1", "0", "0"];

    private void SelectionHeader()
    {
        Line(state.HasSelection ? W("selection-state", state.Dimensions, state.SelectionCells) : W("selection-empty"));
        rows.Add((c, y) =>
        {
            Button(c, y, 0, 86, W("corner1"), owner.WorkspaceSetCorner1, W("aim-corner", 1));
            Button(c, y, 92, 86, W("corner2"), owner.WorkspaceSetCorner2, W("aim-corner", 2));
            Button(c, y, 184, 112, W("deselect"), owner.WorkspaceClearSelection, W("clear-selection"));
        });
    }

    private void SelectionRows()
    {
        SelectionHeader();
        rows.Add((c, y) =>
        {
            Input(c, y, 0, 258, W("blueprint-name"), selectionName, v => selectionName = v);
            Icon(c, 276, y, "save", W("save"), () => SaveSelection(""));
        });
        rows.Add((c, y) =>
        {
            Label(c, y, W("resize"), 0, 126);
            Label(c, y, W("step"), 132, 80);
            Input(c, y, 218, 78, W("amount"), resizeAmount, v => resizeAmount = v, W("resize-step"));
        });
        foreach (string direction in new[] { "up", "down", "north", "south", "east", "west" })
        {
            rows.Add((c, y) =>
            {
                string label = W("direction." + direction);
                Label(c, y, label, 0, 84);
                void Resize(bool grow) => owner.WorkspaceResize(direction, int.TryParse(resizeAmount, out int n) ? Math.Max(1, n) : 1, grow);
                Button(c, y, 90, 100, "+ " + W("grow"), () => Resize(true), W("grow") + " · " + label);
                Button(c, y, 196, 100, "− " + W("shrink"), () => Resize(false), W("shrink") + " · " + label);
            });
        }
    }

    private void ProjectionRows()
    {
        if (!state.HasGhost)
        {
            Line(W("projection-empty"));
            rows.Add((c, y) => Button(c, y, 0, Width, W("open-library"), () => ShowPage(BuildwrightWorkspacePage.Library)));
            return;
        }
        Line(state.MovePreview ? W("move-preview") : state.BlueprintName ?? W("blueprint-empty"));
        rows.Add((c, y) =>
        {
            Button(c, y, 0, 145, LockAction, owner.WorkspaceTogglePlacement, Shortcut(LockAction, "place"));
            CloseProjectionButton(c, y, 151, 145);
        });
        rows.Add((c, y) =>
        {
            string status = W(state.GhostLocked ? "locked" : "following") + $"   {state.RotationDegrees}°";
            Label(c, y, status, 0, 194);
            Button(c, y, 200, 96, "180°", () => owner.WorkspaceRotate(2), W("rotate-180"));
        });
        rows.Add((c, y) =>
        {
            Label(c, y, W("opacity"), 0, 110);
            Input(c, y, 116, 142, W("opacity"), opacity, v => opacity = v, W("alpha-range"));
            Icon(c, 276, y, "check-mark", W("apply"), () =>
            {
                owner.WorkspaceSetOpacity(opacity);
                opacity = owner.GhostOpacity.ToString("0.##");
            });
        });
        rows.Add((c, y) =>
        {
            Label(c, y, W("mirror"), 0, 85);
            Button(c, y, 90, 74, W("mirror-none"), () => owner.WorkspaceSetMirror(MirrorAxis.None), active: state.Mirror == MirrorAxis.None);
            foreach (var axis in new[] { MirrorAxis.X, MirrorAxis.Y, MirrorAxis.Z })
                Button(c, y, 170 + ((int)axis - 1) * 44, 38, axis.ToString(), () => owner.WorkspaceSetMirror(axis),
                    W("mirror") + " " + axis, state.Mirror == axis);
        });
        if (!state.MovePreview) DisplayRows();
        if (!state.GhostLocked) return;
        Line(W("move-relative"));
        rows.Add((c, y) =>
        {
            Icon(c, 12, y, "arrow-left", Shortcut(W("move.left"), "move-left"), () => owner.WorkspaceMoveRelative(0, -1, 0));
            Icon(c, 50, y, "arrow-up", Shortcut(W("move.forward"), "move-forward"), () => owner.WorkspaceMoveRelative(1, 0, 0));
            Icon(c, 88, y, "arrow-down", Shortcut(W("move.back"), "move-back"), () => owner.WorkspaceMoveRelative(-1, 0, 0));
            Icon(c, 126, y, "arrow-right", Shortcut(W("move.right"), "move-right"), () => owner.WorkspaceMoveRelative(0, 1, 0));
            Button(c, y, 158, 66, W("move.up"), () => owner.WorkspaceMoveRelative(0, 0, 1));
            Button(c, y, 230, 66, W("move.down"), () => owner.WorkspaceMoveRelative(0, 0, -1));
        });
    }

    private void DisplayRows()
    {
        Line(W("display"));
        foreach (var pair in new[] { new[] { GhostDisplayMode.Full, GhostDisplayMode.Missing }, new[] { GhostDisplayMode.Wrong, GhostDisplayMode.Difference } })
        {
            rows.Add((c, y) =>
            {
                for (int i = 0; i < 2; i++)
                {
                    var mode = pair[i];
                    string key = mode.ToString().ToLowerInvariant();
                    Button(c, y, i * 151, 145, W("display." + key), () => owner.WorkspaceSetDisplay(key),
                        W("display") + " · " + W("display." + key), state.DisplayMode == mode);
                }
            });
        }
    }

    private void BuildRows()
    {
        Line(state.HasTracker ? W("build-state", state.Progress.ToString("P0"), state.Missing, state.Wrong, state.Extra) : W("build-empty"));
        Pair(W("dock.materials"), owner.WorkspaceOpenMaterials, W("dock.diff"), owner.WorkspaceOpenDiff);
        Line(W("matching"));
        rows.Add((c, y) =>
        {
            foreach (var mode in Enum.GetValues<MatchingMode>())
            {
                string key = mode.ToString().ToLowerInvariant();
                Button(c, y, (int)mode * 101, 94, W("matching." + key), () => owner.WorkspaceSetMatchingMode(key),
                    W("matching") + " · " + W("matching." + key), mode == state.MatchingMode);
            }
        });
        if (!creative) return;
        Line(W("creative-title"), W("creative-note"));
        Pair(W("place-world"), () => Confirm(W("confirm-place"), () => owner.WorkspacePlace(false, false)),
            W("fill-world"), () => Confirm(W("confirm-fill"), () => owner.WorkspacePlace(true, false)), W("confirm-place"), W("confirm-fill"));
        rows.Add((c, y) => Button(c, y, 0, Width, W("clear-extra"),
            () => Confirm(W("confirm-clear-extra"), () => owner.WorkspacePlace(false, true)), W("confirm-clear-extra")));
    }

    private void RegionRows()
    {
        SelectionHeader();
        Line(W("offset"), W("creative-note"));
        rows.Add((c, y) =>
        {
            for (int i = 0; i < 3; i++)
            {
                int axis = i;
                string label = "XYZ"[i].ToString();
                Label(c, y, label, i * 101, 20);
                Input(c, y, i * 101 + 21, 73, label, offsets[i], v => offsets[axis] = v, W("offset-" + label.ToLowerInvariant()));
            }
        });
        void Move(bool move)
        {
            if (offsets.Any(value => !int.TryParse(value, out _)))
            {
                capi.ShowBuildwrightError(W("invalid-offset"));
                return;
            }
            int[] delta = offsets.Select(int.Parse).ToArray();
            Confirm(W(move ? "confirm-move-region" : "confirm-clone") + $" ({string.Join(", ", delta)})",
                () => owner.WorkspaceCloneOrMoveRegion(move, delta[0], delta[1], delta[2]));
        }
        Pair(W("clone"), () => Move(false), W("move-region"), () => Move(true), W("confirm-clone"), W("confirm-move-region"));
        rows.Add((c, y) =>
        {
            Label(c, y, W("rotate-region"), 0, 210);
            Icon(c, 238, y, "anticlockwise-rotation", W("rotate-left"), () => Confirm(W("confirm-rotate-region"), () => owner.WorkspaceRotateRegion(-1)));
            Icon(c, 276, y, "clockwise-rotation", W("rotate-right"), () => Confirm(W("confirm-rotate-region"), () => owner.WorkspaceRotateRegion(1)));
        });
        Pair(W("mirror-region") + " X", () => Confirm(W("confirm-mirror-region"), () => owner.WorkspaceMirrorRegion(MirrorAxis.X)),
            W("clear-region"), () => Confirm(W("confirm-clear-region"), owner.WorkspaceClearRegion), W("confirm-mirror-region"), W("confirm-clear-region"));
    }
}
