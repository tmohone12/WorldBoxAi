using System.Collections.Generic;
using UnityEngine;

namespace BoxAI
{
    internal sealed class PanelSkin
    {
        private static readonly Color32 Ink = new Color32(28, 33, 34, 255);
        private static readonly Color32 Paper = new Color32(242, 239, 225, 255);
        private static readonly Color32 Muted = new Color32(184, 198, 189, 255);
        private static readonly Color32 Gold = new Color32(244, 204, 124, 255);
        private static readonly Color32 Line = new Color32(75, 87, 82, 255);
        private static readonly Color32 Panel = new Color32(39, 47, 46, 255);
        private readonly List<Texture2D> textures = new List<Texture2D>();
        internal readonly GUIStyle Window, Card, Heading, Title, Section, Body, Detail, Accent, Button,
            Active, Primary, Stop, Field, Tabs, CurrentTab, Inset, ModelOption, SelectedModelOption;

        internal PanelSkin()
        {
            Window = Surface(Panel, new Color32(109, 117, 100, 255), 12);
            Card = Surface(new Color32(49, 60, 56, 255), Line, 12);
            Inset = Surface(Ink, Line, 3);
            Title = Label(18, Paper, true);
            Heading = Label(22, Paper, true);
            Section = Label(15, Paper, true);
            Body = Label(14, Paper);
            Detail = Label(13, Muted);
            Accent = Label(13, Gold, true);
            Button = Control(new Color32(56, 67, 62, 255), Paper, Line);
            Active = Control(new Color32(80, 78, 56, 255), Gold, new Color32(166, 143, 91, 255));
            ModelOption = ModelRow(Button);
            SelectedModelOption = ModelRow(Active);
            Primary = Control(new Color32(232, 192, 112, 255), Ink, new Color32(255, 216, 144, 255));
            Primary.fontStyle = FontStyle.Bold;
            Stop = Control(new Color32(81, 57, 51, 255), new Color32(255, 218, 197, 255), new Color32(133, 90, 77, 255));
            Tabs = Control(Panel, Muted, Panel);
            CurrentTab = Control(new Color32(60, 67, 57, 255), Gold, new Color32(121, 115, 81, 255));
            CurrentTab.fontStyle = FontStyle.Bold;
            Field = new GUIStyle(GUI.skin.textField) { fontSize = 14, richText = false,
                padding = new RectOffset(9, 9, 5, 5), fixedHeight = 32, margin = new RectOffset(0, 0, 2, 4),
                border = new RectOffset(2, 2, 2, 2), overflow = new RectOffset(), contentOffset = Vector2.zero };
            Field.normal.background = Frame(Ink, Line);
            Field.focused.background = Frame(Ink, Gold);
            Field.hover.background = Field.normal.background;
            Field.normal.textColor = Field.hover.textColor = Field.focused.textColor = Paper;
            PromptField = new GUIStyle(Field) { fixedHeight = 0, wordWrap = true, alignment = TextAnchor.UpperLeft };
        }

        internal readonly GUIStyle PromptField;

        private static GUIStyle ModelRow(GUIStyle button) => new GUIStyle(button) {
            alignment = TextAnchor.MiddleLeft, fixedHeight = 0, wordWrap = true, richText = false,
            clipping = TextClipping.Clip, padding = new RectOffset(9, 9, 6, 6) };

        private static GUIStyle Label(int size, Color color, bool bold = false)
        {
            var style = new GUIStyle(GUI.skin.label) { fontSize = size, wordWrap = true, richText = false,
                fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(0, 0, 1, 1), margin = new RectOffset(0, 0, 0, 0) };
            style.normal.textColor = color;
            return style;
        }

        private Texture2D Frame(Color fill, Color edge)
        {
            var t = new Texture2D(5, 5, TextureFormat.RGBA32, false) {
                filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < 5; y++)
            for (int x = 0; x < 5; x++) t.SetPixel(x, y, x == 0 || y == 0 || x == 4 || y == 4 ? edge : fill);
            t.Apply(false, true);
            textures.Add(t);
            return t;
        }

        private GUIStyle Surface(Color fill, Color edge, int padding)
        {
            var style = new GUIStyle { border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(padding, padding, padding, padding) };
            style.normal.background = Frame(fill, edge);
            style.onNormal.background = style.normal.background;
            return style;
        }

        private GUIStyle Control(Color fill, Color text, Color edge)
        {
            var style = Surface(fill, edge, 3);
            style.font = GUI.skin.button.font;
            style.fontSize = 13;
            style.alignment = TextAnchor.MiddleCenter;
            style.fixedHeight = 30;
            style.margin = new RectOffset(2, 2, 1, 1);
            style.hover.background = Frame(Color.Lerp(fill, Color.white, 0.09f), edge);
            style.active.background = Frame(Color.Lerp(fill, Color.black, 0.12f), edge);
            style.focused.background = Frame(fill, Gold);
            style.normal.textColor = style.hover.textColor = style.active.textColor = style.focused.textColor = text;
            return style;
        }

        internal void Dispose()
        {
            foreach (var texture in textures) Object.Destroy(texture);
            textures.Clear();
        }
    }
}
