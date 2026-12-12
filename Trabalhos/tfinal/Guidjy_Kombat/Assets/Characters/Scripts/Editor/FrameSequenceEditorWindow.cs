using System;
using System.Collections.Generic;
using System.Linq;
using Characters.Combat;
using UnityEditor;
using UnityEngine;

namespace Characters.EditorTools
{
    /// <summary>
    /// Tools > Guidjy Kombat > Box Editor. Edits the frames of a <see cref="FrameSequence"/> or <see cref="MoveData"/>:
    /// hurtboxes (green) and hitboxes (red) in sprite-canvas pixels, frame ticks, hit index, velocity and
    /// invulnerability. Click a box to select it, drag to move, drag its corner handle to resize.
    /// Any edit marks the asset handEdited, so the Aoko data importer won't overwrite it.
    /// </summary>
    public class FrameSequenceEditorWindow : EditorWindow
    {
        private enum BoxKind { Hurt, Hit }

        private FrameSequence sequence;
        private int frameIndex;
        private int zoom = 3;
        private BoxKind selectedKind;
        private int selectedBox = -1;
        private bool playing;
        private double playStart;
        private Vector2 listScroll;
        private Vector2 sideScroll;

        // Dragging
        private bool dragging;
        private bool resizing;
        private Vector2 dragStartMouse;
        private Box dragStartBox;

        private static readonly Color HurtColor = new(0.2f, 1f, 0.3f);
        private static readonly Color HitColor = new(1f, 0.25f, 0.25f);

        [MenuItem("Tools/Guidjy Kombat/Box Editor")]
        public static void Open() => GetWindow<FrameSequenceEditorWindow>("Box Editor");

        private void OnEnable()
        {
            Selection.selectionChanged += OnSelectionChanged;
            OnSelectionChanged();
        }

        private void OnDisable() => Selection.selectionChanged -= OnSelectionChanged;

        private void OnSelectionChanged()
        {
            if (Selection.activeObject is FrameSequence seq && seq != sequence)
            {
                sequence = seq;
                frameIndex = 0;
                selectedBox = -1;
                Repaint();
            }
        }

        private void Update()
        {
            if (!playing || sequence == null || sequence.frames.Count == 0) return;
            int tick = (int)((EditorApplication.timeSinceStartup - playStart) * 60.0);
            int total = sequence.TotalTicks;
            if (!sequence.loop && tick >= total) playing = false;
            int t = sequence.loop && total > 0 ? tick % total : Mathf.Min(tick, total - 1);
            int index = sequence.FrameAtTick(t);
            if (index != frameIndex)
            {
                frameIndex = index;
                Repaint();
            }
        }

        private void OnGUI()
        {
            DrawToolbar();
            if (sequence == null)
            {
                EditorGUILayout.HelpBox("Select a FrameSequence or MoveData asset (e.g. Aoko/Data/Moves/5A).", MessageType.Info);
                return;
            }
            if (sequence.frames.Count == 0)
            {
                EditorGUILayout.HelpBox("This sequence has no frames.", MessageType.Warning);
                return;
            }
            frameIndex = Mathf.Clamp(frameIndex, 0, sequence.frames.Count - 1);

            EditorGUILayout.BeginHorizontal();
            DrawFrameList();
            DrawCanvas();
            DrawFrameInspector();
            EditorGUILayout.EndHorizontal();
        }

        // ---------------------------------------------------------------- toolbar

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            var picked = (FrameSequence)EditorGUILayout.ObjectField(sequence, typeof(FrameSequence), false, GUILayout.Width(240));
            if (picked != sequence)
            {
                sequence = picked;
                frameIndex = 0;
                selectedBox = -1;
            }
            GUILayout.Space(8);
            GUILayout.Label("Zoom", GUILayout.Width(36));
            zoom = EditorGUILayout.IntSlider(zoom, 1, 4, GUILayout.Width(140));

            using (new EditorGUI.DisabledScope(sequence == null))
            {
                if (GUILayout.Button("◀", EditorStyles.toolbarButton, GUILayout.Width(28))) StepFrame(-1);
                if (GUILayout.Button(playing ? "■" : "▶", EditorStyles.toolbarButton, GUILayout.Width(28)))
                {
                    playing = !playing;
                    playStart = EditorApplication.timeSinceStartup;
                }
                if (GUILayout.Button("▶|", EditorStyles.toolbarButton, GUILayout.Width(28))) StepFrame(1);
            }

            GUILayout.FlexibleSpace();
            if (sequence != null)
            {
                string info = sequence is MoveData move
                    ? $"{move.displayName}  first active tick {move.FirstActiveTick} (wiki {move.wikiFirstActive})  total {sequence.TotalTicks}"
                    : $"total {sequence.TotalTicks} ticks{(sequence.loop ? ", loops" : "")}";
                GUILayout.Label(info + (sequence.handEdited ? "  [hand edited]" : ""));
                if (GUILayout.Button("Save", EditorStyles.toolbarButton, GUILayout.Width(50))) AssetDatabase.SaveAssets();
            }
            EditorGUILayout.EndHorizontal();
        }

        private void StepFrame(int delta)
        {
            playing = false;
            int n = sequence.frames.Count;
            frameIndex = ((frameIndex + delta) % n + n) % n;
            selectedBox = -1;
        }

        // ---------------------------------------------------------------- frame list

        private void DrawFrameList()
        {
            listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.Width(150));
            int tick = 0;
            for (int i = 0; i < sequence.frames.Count; i++)
            {
                SequenceFrame f = sequence.frames[i];
                string name = f.sprite != null ? f.sprite.name : "(none)";
                string label = $"{i,2}  t{tick + 1}  {name}{(f.HasHit ? "  ●" : "")}";
                GUIStyle style = i == frameIndex ? EditorStyles.boldLabel : EditorStyles.label;
                if (GUILayout.Button(label, style))
                {
                    playing = false;
                    frameIndex = i;
                    selectedBox = -1;
                }
                tick += Mathf.Max(1, f.ticks);
            }
            EditorGUILayout.EndScrollView();
        }

        // ---------------------------------------------------------------- canvas

        private void DrawCanvas()
        {
            SequenceFrame frame = sequence.frames[frameIndex];
            Vector2 canvasSize = frame.sprite != null ? frame.sprite.rect.size : new Vector2(256, 256);
            Rect area = GUILayoutUtility.GetRect(canvasSize.x * zoom, canvasSize.y * zoom,
                GUILayout.Width(canvasSize.x * zoom), GUILayout.Height(canvasSize.y * zoom));

            EditorGUI.DrawRect(area, new Color(0.18f, 0.18f, 0.2f));
            if (frame.sprite != null)
            {
                Texture2D tex = frame.sprite.texture;
                Rect tr = frame.sprite.textureRect;
                var uv = new Rect(tr.x / tex.width, tr.y / tex.height, tr.width / tex.width, tr.height / tex.height);
                GUI.DrawTextureWithTexCoords(area, tex, uv, true);
            }

            // Pivot cross and the feet line used by the generator.
            Handles.color = new Color(1f, 1f, 1f, 0.25f);
            Vector2 c = area.position + canvasSize * 0.5f * zoom;
            Handles.DrawLine(new Vector3(c.x, area.yMin), new Vector3(c.x, area.yMax));
            Handles.DrawLine(new Vector3(area.xMin, c.y), new Vector3(area.xMax, c.y));

            DrawBoxes(area, frame.hurtboxes, BoxKind.Hurt, HurtColor);
            DrawBoxes(area, frame.hitboxes, BoxKind.Hit, HitColor);
            HandleMouse(area, frame);
        }

        private void DrawBoxes(Rect area, Box[] boxes, BoxKind kind, Color color)
        {
            if (boxes == null) return;
            for (int i = 0; i < boxes.Length; i++)
            {
                Rect r = ToScreen(area, boxes[i]);
                bool selected = kind == selectedKind && i == selectedBox;
                Handles.DrawSolidRectangleWithOutline(r, new Color(color.r, color.g, color.b, selected ? 0.3f : 0.15f), color);
                if (selected)
                {
                    EditorGUI.DrawRect(HandleRect(r), color);
                }
            }
        }

        private Rect ToScreen(Rect area, Box b) => new(area.x + b.x * zoom, area.y + b.y * zoom, b.w * zoom, b.h * zoom);

        private static Rect HandleRect(Rect r) => new(r.xMax - 5, r.yMax - 5, 10, 10);

        private void HandleMouse(Rect area, SequenceFrame frame)
        {
            Event e = Event.current;
            switch (e.type)
            {
                case EventType.MouseDown when e.button == 0 && area.Contains(e.mousePosition):
                {
                    // The resize handle of the selected box takes priority, then the topmost box under the mouse.
                    Box[] selectedArray = BoxesOf(frame, selectedKind);
                    if (selectedBox >= 0 && selectedArray != null && selectedBox < selectedArray.Length &&
                        HandleRect(ToScreen(area, selectedArray[selectedBox])).Contains(e.mousePosition))
                    {
                        BeginDrag(e, selectedArray[selectedBox], resize: true);
                        break;
                    }

                    selectedBox = -1;
                    foreach (BoxKind kind in new[] { BoxKind.Hit, BoxKind.Hurt })
                    {
                        Box[] boxes = BoxesOf(frame, kind);
                        for (int i = boxes.Length - 1; i >= 0; i--)
                        {
                            if (!ToScreen(area, boxes[i]).Contains(e.mousePosition)) continue;
                            selectedKind = kind;
                            selectedBox = i;
                            BeginDrag(e, boxes[i], resize: false);
                            goto done;
                        }
                    }
                    done:
                    Repaint();
                    break;
                }
                case EventType.MouseDrag when dragging:
                {
                    Vector2 delta = (e.mousePosition - dragStartMouse) / zoom;
                    var b = dragStartBox;
                    if (resizing)
                    {
                        b.w = Mathf.Max(1, dragStartBox.w + Mathf.RoundToInt(delta.x));
                        b.h = Mathf.Max(1, dragStartBox.h + Mathf.RoundToInt(delta.y));
                    }
                    else
                    {
                        b.x = dragStartBox.x + Mathf.RoundToInt(delta.x);
                        b.y = dragStartBox.y + Mathf.RoundToInt(delta.y);
                    }
                    Edit("Edit box", () => BoxesOf(frame, selectedKind)[selectedBox] = b);
                    e.Use();
                    break;
                }
                case EventType.MouseUp when dragging:
                    dragging = false;
                    e.Use();
                    break;
            }
        }

        private void BeginDrag(Event e, Box box, bool resize)
        {
            dragging = true;
            resizing = resize;
            dragStartMouse = e.mousePosition;
            dragStartBox = box;
            e.Use();
        }

        private static Box[] BoxesOf(SequenceFrame frame, BoxKind kind)
        {
            if (kind == BoxKind.Hurt) return frame.hurtboxes ??= Array.Empty<Box>();
            return frame.hitboxes ??= Array.Empty<Box>();
        }

        // ---------------------------------------------------------------- inspector

        private void DrawFrameInspector()
        {
            SequenceFrame frame = sequence.frames[frameIndex];
            sideScroll = EditorGUILayout.BeginScrollView(sideScroll, GUILayout.MinWidth(260));

            EditorGUILayout.LabelField($"Frame {frameIndex}", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            var sprite = (Sprite)EditorGUILayout.ObjectField("Sprite", frame.sprite, typeof(Sprite), false);
            int ticks = EditorGUILayout.IntField("Ticks", frame.ticks);
            int hitIndex = EditorGUILayout.IntField(new GUIContent("Hit index", "Index into the move's hits, -1 for none"), frame.hitIndex);
            bool setVx = EditorGUILayout.Toggle("Set velocity X", frame.setVelocityX);
            float vx = setVx ? EditorGUILayout.FloatField("Velocity X", frame.velocityX) : frame.velocityX;
            bool strike = EditorGUILayout.Toggle("Strike invulnerable", frame.strikeInvuln);
            bool thr = EditorGUILayout.Toggle("Throw invulnerable", frame.throwInvuln);
            if (EditorGUI.EndChangeCheck())
            {
                Edit("Edit frame", () =>
                {
                    frame.sprite = sprite;
                    frame.ticks = Mathf.Max(1, ticks);
                    frame.hitIndex = hitIndex;
                    frame.setVelocityX = setVx;
                    frame.velocityX = vx;
                    frame.strikeInvuln = strike;
                    frame.throwInvuln = thr;
                });
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Boxes", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("+ Hurt")) AddBox(frame, BoxKind.Hurt);
            if (GUILayout.Button("+ Hit")) AddBox(frame, BoxKind.Hit);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(selectedBox < 0))
            {
                if (GUILayout.Button("Delete selected"))
                {
                    Edit("Delete box", () =>
                    {
                        List<Box> list = BoxesOf(frame, selectedKind).ToList();
                        list.RemoveAt(selectedBox);
                        SetBoxes(frame, selectedKind, list.ToArray());
                    });
                    selectedBox = -1;
                }
            }
            using (new EditorGUI.DisabledScope(frameIndex == 0))
            {
                if (GUILayout.Button("Copy previous"))
                {
                    SequenceFrame prev = sequence.frames[frameIndex - 1];
                    Edit("Copy boxes", () =>
                    {
                        frame.hurtboxes = (Box[])prev.hurtboxes.Clone();
                        frame.hitboxes = (Box[])prev.hitboxes.Clone();
                    });
                }
            }
            EditorGUILayout.EndHorizontal();

            if (selectedBox >= 0 && selectedBox < BoxesOf(frame, selectedKind).Length)
            {
                Box b = BoxesOf(frame, selectedKind)[selectedBox];
                EditorGUILayout.LabelField($"Selected {selectedKind} box {selectedBox}");
                EditorGUI.BeginChangeCheck();
                b.x = EditorGUILayout.IntField("x", b.x);
                b.y = EditorGUILayout.IntField("y", b.y);
                b.w = Mathf.Max(1, EditorGUILayout.IntField("w", b.w));
                b.h = Mathf.Max(1, EditorGUILayout.IntField("h", b.h));
                if (EditorGUI.EndChangeCheck())
                {
                    int index = selectedBox;
                    BoxKind kind = selectedKind;
                    Edit("Edit box", () => BoxesOf(frame, kind)[index] = b);
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox("Boxes are in canvas pixels (x right, y down), facing right. The cross marks the sprite pivot. " +
                                    "Edits mark the asset as hand edited so the importer keeps them.", MessageType.None);
            EditorGUILayout.EndScrollView();
        }

        private void AddBox(SequenceFrame frame, BoxKind kind)
        {
            Edit("Add box", () =>
            {
                List<Box> list = BoxesOf(frame, kind).ToList();
                list.Add(new Box(120, 120, 30, 30));
                SetBoxes(frame, kind, list.ToArray());
            });
            selectedKind = kind;
            selectedBox = BoxesOf(frame, kind).Length - 1;
        }

        private static void SetBoxes(SequenceFrame frame, BoxKind kind, Box[] boxes)
        {
            if (kind == BoxKind.Hurt) frame.hurtboxes = boxes;
            else frame.hitboxes = boxes;
        }

        private void Edit(string undoName, Action change)
        {
            Undo.RecordObject(sequence, undoName);
            change();
            sequence.handEdited = true;
            EditorUtility.SetDirty(sequence);
            Repaint();
        }
    }
}
