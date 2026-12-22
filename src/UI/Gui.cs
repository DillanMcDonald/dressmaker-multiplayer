using UnityEngine;

namespace DressmakerVersus
{
    /// <summary>Shared IMGUI styling. Temporary look until the screens move to uGUI.</summary>
    internal static class Gui
    {
        public static GUIStyle Window, Title, Label, Small, Button, BigButton, Row;
        private static Texture2D _bg, _row, _btn, _btnHover;

        public static void Init()
        {
            if (Window != null) return;
            _bg = Solid(new Color(0.16f, 0.12f, 0.16f, 0.97f));
            _row = Solid(new Color(1f, 1f, 1f, 0.06f));
            _btn = Solid(new Color(0.85f, 0.45f, 0.55f, 1f));
            _btnHover = Solid(new Color(0.95f, 0.55f, 0.65f, 1f));

            Window = new GUIStyle(GUI.skin.box) { padding = new RectOffset(24, 24, 20, 20) };
            Window.normal.background = _bg;
            Title = new GUIStyle(GUI.skin.label) { fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            Title.normal.textColor = new Color(1f, 0.85f, 0.9f);
            Label = new GUIStyle(GUI.skin.label) { fontSize = 18, wordWrap = true };
            Label.normal.textColor = Color.white;
            Small = new GUIStyle(Label) { fontSize = 14 };
            Small.normal.textColor = new Color(1f, 1f, 1f, 0.65f);
            Row = new GUIStyle(GUI.skin.box) { padding = new RectOffset(10, 10, 6, 6), margin = new RectOffset(0, 0, 2, 2) };
            Row.normal.background = _row;
            Button = new GUIStyle(GUI.skin.button) { fontSize = 17, padding = new RectOffset(12, 12, 6, 6) };
            Button.normal.background = _btn;
            Button.hover.background = _btnHover;
            Button.active.background = _btnHover;
            Button.normal.textColor = Button.hover.textColor = Button.active.textColor = Color.white;
            BigButton = new GUIStyle(Button) { fontSize = 22, fontStyle = FontStyle.Bold, padding = new RectOffset(16, 16, 10, 10) };
        }

        /// <summary>UI scale: layouts are authored for ~900px tall and scaled to the real screen.</summary>
        public static float Scale => Mathf.Max(1f, Screen.height / 900f);
        public static float VW => Screen.width / Scale;
        public static float VH => Screen.height / Scale;

        /// <summary>Call at the start of every OnGUI drawing pass.</summary>
        public static void Begin()
        {
            Init();
            float s = Scale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
        }

        /// <summary>Centered, but always below the status bar at the top.</summary>
        public static Rect Centered(float w, float h)
        {
            h = Mathf.Min(h, VH - 60);
            return new Rect((VW - w) / 2f, Mathf.Max(48f, (VH - h) / 2f), w, h);
        }

        /// <summary>"[-] value [+]" stepper. Returns the new value.</summary>
        public static int Stepper(string label, int value, int step, int min, int max, bool editable, string shown = null)
        {
            GUILayout.BeginHorizontal(Row);
            GUILayout.Label(label, Label, GUILayout.Width(260));
            GUI.enabled = editable && value > min;
            if (GUILayout.Button("-", Button, GUILayout.Width(40))) value = Mathf.Max(min, value - step);
            GUI.enabled = true;
            GUILayout.Label(shown ?? value.ToString(), Label, GUILayout.Width(110));
            GUI.enabled = editable && value < max;
            if (GUILayout.Button("+", Button, GUILayout.Width(40))) value = Mathf.Min(max, value + step);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            return value;
        }

        public static bool Toggle(string label, bool value, bool editable)
        {
            GUILayout.BeginHorizontal(Row);
            GUILayout.Label(label, Label, GUILayout.Width(260));
            GUI.enabled = editable;
            if (GUILayout.Button(value ? "On" : "Off", Button, GUILayout.Width(80))) value = !value;
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            return value;
        }

        private static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }
    }
}
