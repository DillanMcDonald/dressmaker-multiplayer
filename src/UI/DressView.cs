using System;
using System.Linq;
using Framework;
using Steamworks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DressmakerVersus
{
    /// <summary>
    /// A closer look at a dress while voting: it goes on the photo studio's mannequin, the way the sketchbook shows an
    /// old dress, with the studio's own camera controls to turn and zoom. The ballot waits, hidden, with the picks kept.
    /// </summary>
    internal static class DressView
    {
        private static Canvas _canvas;
        private const float Width = 260;
        private static TMP_Text _clock;
        private static Button _back;
        private static RectTransform _root, _safe;
        private static string _label;
        private static float _next;
        private static bool _pressed;
        /// <summary>The viewer's own studio backdrop and light, put back when they leave.</summary>
        private static (int environment, int light) _ownStudio = (-1, -1);
        private static float _fieldOfView;
        private static readonly System.Collections.Generic.List<GameObject> _hidden = new System.Collections.Generic.List<GameObject>();

        /// <summary>
        /// Just the mannequin and the arrows that turn and zoom it: the studio's photo tools (environment, light,
        /// viewfinder, Take Photo, export) are put away while looking, and back when we leave.
        /// </summary>
        private static void HideStudioTools(PhotoScene studio)
        {
            var keep = studio.cameraControls != null ? studio.cameraControls.transform : null;
            void Hide(GameObject go)
            {
                if (go == null || !go.activeSelf || _hidden.Contains(go)) return;
                go.SetActive(false);
                _hidden.Add(go);
            }
            // The whole panel a tool sits in, up to (not including) whatever also holds the camera arrows.
            void HidePanel(Transform t)
            {
                if (t == null) return;
                while (t.parent != null && t.parent.GetComponent<Canvas>() == null && (keep == null || !keep.IsChildOf(t.parent))) t = t.parent;
                if (keep != null && keep.IsChildOf(t)) return;
                Hide(t.gameObject);
            }
            HidePanel(studio.environmentControls);
            HidePanel(studio.takePhotoButton != null ? studio.takePhotoButton.transform : null);
            foreach (var v in HarmonyLib.Traverse.Create(studio).Field("viewfinderObjects").GetValue<GameObject[]>() ?? new GameObject[0]) Hide(v);
            Hide(studio.submissionPanel);
        }

        private static void ShowStudioTools()
        {
            foreach (var go in _hidden) if (go != null) go.SetActive(true);
            _hidden.Clear();
        }

        public static bool IsOpen => _canvas != null;

        public static bool Has(CSteamID id) => Match.DressJsons.ContainsKey(id);

        private static GameManager GM => SingletonBehaviour<GameManager>.HasInstance ? SingletonBehaviour<GameManager>.Instance : null;

        public static void Open(CSteamID id, string label)
        {
            if (IsOpen || Match.Phase != MatchPhase.Voting || !Match.DressJsons.TryGetValue(id, out var json)) return;
            var gm = GM;
            if (gm == null || !SingletonBehaviour<PhotoScene>.HasInstance || !Theme.Ready) return;
            if (!gm.allowSceneChange || gm.HasPendingUnlocks) { Notify.Show("Just a moment, the workshop's busy..."); return; }
            var studio = SingletonBehaviour<PhotoScene>.Instance;
            _ownStudio = Studio.Current();
            try
            {
                studio.LoadDress(DressJson.Read(json), null);
                studio.SetActiveDressMode(isActive: false);
                gm.SetScene(GameManager.Scene.Photo);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Couldn't show the dress in 3D: " + e);
                Try(studio.ClearDisplayDress);
                Notify.Show("Couldn't lay that dress out, sorry.", 4f);
                return;
            }
            if (gm.CurrentScene != GameManager.Scene.Photo) { Try(studio.ClearDisplayDress); return; }
            Try(() => HideStudioTools(studio));
            // In its maker's studio: the backdrop and light they chose for its photo.
            if (Match.DressStudios.TryGetValue(id, out var look)) Studio.Apply(look);
            _fieldOfView = Camera.main != null ? Camera.main.fieldOfView : 0;

            Plugin.Log.LogInfo($"Showing {label} in 3D");
            Theme.Sound("pageTurnSound");
            VoteWindow.SetHidden(true);
            _label = label;
            BuildCard();
            Match.Submissions.TryGetValue(id, out var sub);
            BuildScores(sub?.objectives);
            _next = 0;
            Update();
        }

        /// <summary>
        /// A tall card down the left edge, in the frame the sewing clock wears (under the studio's back button,
        /// where the clock sits while sewing): what you're looking at, how to turn it, the vote's clock and the way back.
        /// </summary>
        private static void BuildCard()
        {
            _canvas = Theme.Canvas("DressmakerVersus.DressView", 101);
            _safe = Theme.NewRect("PlayArea", _canvas.transform);
            Theme.Pin(_safe, new Vector2(0.5f, 0.5f), Vector2.zero);
            FitPlayArea();

            _root = Theme.Tab(_safe, out var heading);
            Theme.Pin(_root, new Vector2(0, 1), new Vector2(6, -108));
            bool framed = SewingClock.WearHudFrame(_root);
            Theme.IgnoreLayout(_root.Find("Back"));
            var col = _root.gameObject.AddComponent<VerticalLayoutGroup>();
            col.padding = new RectOffset(22, 22, 22, 24);
            col.spacing = 14;
            col.childAlignment = TextAnchor.UpperCenter;
            col.childControlWidth = col.childControlHeight = true;
            col.childForceExpandWidth = true;
            col.childForceExpandHeight = false;
            var fit = _root.gameObject.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _root.sizeDelta = new Vector2(Width, 0);
            Color ink = framed ? Theme.Ink : heading.color;

            heading.text = "A closer look";
            heading.fontSize = 22;
            heading.alignment = TextAlignmentOptions.Center;
            heading.color = ink;
            Theme.Size(heading, -1, 28);

            var name = Theme.Text(_root, _label, 32, align: TextAlignmentOptions.Center, fit: true);
            name.color = ink;
            Theme.Size(name, -1, 84);

            var how = Theme.Text(_root, "Drag it to turn it and scroll to zoom, or use the arrows on the right.", 22, body: true, align: TextAlignmentOptions.Center);
            how.color = ink;

            _clock = Theme.Text(_root, "", 26, align: TextAlignmentOptions.Center, singleLine: true, fit: true);
            _clock.color = ink;
            Theme.Size(_clock, -1, 32);

            _back = Theme.Button(_root, "Back to the vote", Close, Width - 44, 70, 28);
            _pressed = false;
        }

        private static RectTransform _scores;
        private static readonly Vector3[] Corners = new Vector3[4];

        /// <summary>How the dress did against the brief, in the frame of the left card, under the studio's camera arrows.</summary>
        private static void BuildScores(System.Collections.Generic.List<ObjectiveScore> objectives)
        {
            _scores = null;
            if (objectives == null || objectives.Count == 0) return;
            _scores = Theme.Tab(_canvas.transform, out var heading);
            bool framed = SewingClock.WearHudFrame(_scores);
            Theme.IgnoreLayout(_scores.Find("Back"));
            var col = _scores.gameObject.AddComponent<VerticalLayoutGroup>();
            col.padding = new RectOffset(22, 22, 18, 22);
            col.spacing = 6;
            col.childAlignment = TextAnchor.UpperCenter;
            col.childControlWidth = col.childControlHeight = true;
            col.childForceExpandWidth = true;
            col.childForceExpandHeight = false;
            _scores.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            heading.text = "Must-haves";
            heading.fontSize = 22;
            heading.alignment = TextAlignmentOptions.Center;
            if (framed) heading.color = Theme.Ink;
            Theme.Size(heading, -1, 28);
            float width = PlaceScores() - 44;
            foreach (var o in objectives) VoteWindow.Bar(_scores, o, width);
        }

        /// <summary>Just under the camera arrows, as wide as they are; the right edge if they can't be found. Returns the width.</summary>
        private static float PlaceScores()
        {
            if (_scores == null) return 0;
            var root = (RectTransform)_canvas.transform;
            _scores.anchorMin = _scores.anchorMax = new Vector2(0.5f, 0.5f);
            _scores.pivot = new Vector2(0, 1);
            float width = 340;
            try
            {
                var cc = SingletonBehaviour<PhotoScene>.HasInstance ? SingletonBehaviour<PhotoScene>.Instance.cameraControls : null;
                var rt = cc != null ? cc.transform as RectTransform : null;
                if (rt != null && rt.gameObject.activeInHierarchy)
                {
                    var c = rt.GetComponentInParent<Canvas>()?.rootCanvas;
                    Camera cam = c == null || c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera;
                    rt.GetWorldCorners(Corners);
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(root, RectTransformUtility.WorldToScreenPoint(cam, Corners[0]), null, out var a);
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(root, RectTransformUtility.WorldToScreenPoint(cam, Corners[3]), null, out var b);
                    width = Mathf.Max(260, b.x - a.x);
                    _scores.anchoredPosition = a + new Vector2(0, -10);
                    _scores.sizeDelta = new Vector2(width, _scores.sizeDelta.y);
                    return width;
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("Dress view: couldn't find the camera arrows: " + e.Message); }
            var r = root.rect;
            float half = Mathf.Min(r.width, r.height * 16f / 9f) / 2;
            _scores.anchoredPosition = new Vector2(half - width - 6, r.height / 2 - 420);
            _scores.sizeDelta = new Vector2(width, _scores.sizeDelta.y);
            return width;
        }

        /// <summary>The game is pillarboxed to 16:9 on wide screens; keep the card inside the picture.</summary>
        private static void FitPlayArea()
        {
            var r = ((RectTransform)_canvas.transform).rect;
            _safe.sizeDelta = new Vector2(Mathf.Min(r.width, r.height * 16f / 9f), r.height);
        }

        /// <summary>Every frame: the clock, and back to the vote if it moved on or the studio was left some other way.</summary>
        public static void Update()
        {
            if (!IsOpen) return;
            var gm = GM;
            if (Match.Phase != MatchPhase.Voting || !VersusProfile.InGame || gm == null || gm.CurrentScene != GameManager.Scene.Photo)
            {
                Close();
                return;
            }
            // The studio's own input handling can eat the button's click, so watch the mouse here as well.
            bool over = _back != null && RectTransformUtility.RectangleContainsScreenPoint((RectTransform)_back.transform, Input.mousePosition, null);
            if (Input.GetMouseButtonDown(0)) _pressed = over;
            if (Input.GetMouseButtonUp(0) && _pressed && over) { Close(); return; }
            Zoom();
            if (Input.GetMouseButtonDown(0) && !over && (GM.IsPaused || InputReader.PointerOverUI)) LogPointer();

            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.25f;
            FitPlayArea();
            PlaceScores();
            string text = "";
            if (Match.VoteEndsAt > 0)
            {
                int left = Mathf.Max(0, Mathf.CeilToInt(Match.VoteEndsAt - Time.realtimeSinceStartup));
                text = $"{left / 60}:{left % 60:00} left to vote";
            }
            if (_clock.text != text) _clock.text = text;
            _clock.gameObject.SetActive(text.Length > 0);
        }

        /// <summary>The scroll wheel zooms (the studio's own zoom arrows change the same thing); dragging turns the dress.</summary>
        private static void Zoom()
        {
            float wheel = Input.mouseScrollDelta.y;
            var cam = Camera.main;
            if (wheel == 0 || cam == null || SingletonBehaviour<GameManager>.Instance.IsPaused) return;
            cam.fieldOfView = Mathf.Clamp(cam.fieldOfView - wheel * 2.5f, 15f, 45f);
        }

        /// <summary>Diagnostics for a press that can't turn the dress (the studio ignores the mouse when paused or over its UI): what's in the way.</summary>
        private static void LogPointer()
        {
            try
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                if (es == null) { Plugin.Log.LogInfo("Dress view: no event system"); return; }
                var hits = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
                es.RaycastAll(new UnityEngine.EventSystems.PointerEventData(es) { position = Input.mousePosition }, hits);
                int ui = LayerMask.NameToLayer("UI");
                var names = string.Join(", ", hits.Take(6).Select(h => $"{Path(h.gameObject.transform)}{(h.gameObject.layer == ui ? " [UI]" : "")}"));
                Plugin.Log.LogInfo($"Dress view click: paused={GM?.IsPaused} (options={GM?.optionsMenu?.IsShowing}, rename={Sketchbook.ShowingRename}), overUI={InputReader.PointerOverUI}, hits={hits.Count}: {names}");
            }
            catch (Exception e) { Plugin.Log.LogInfo("Dress view click: " + e.Message); }
        }

        private static string Path(Transform t)
        {
            string p = t.name;
            for (int i = 0; i < 3 && t.parent != null; i++) { t = t.parent; p = t.name + "/" + p; }
            return p;
        }

        public static void Close()
        {
            if (!IsOpen) return;
            Plugin.Log.LogInfo("Back to the vote");
            Theme.Sound("pageTurnSound");
            Object.Destroy(_canvas.gameObject);
            _canvas = null;
            Try(() => Studio.Apply(_ownStudio));
            if (_fieldOfView > 0 && Camera.main != null) Camera.main.fieldOfView = _fieldOfView;
            Try(ShowStudioTools);
            if (SingletonBehaviour<PhotoScene>.HasInstance) Try(SingletonBehaviour<PhotoScene>.Instance.ClearDisplayDress);
            var gm = GM;
            if (gm != null && gm.CurrentScene == GameManager.Scene.Photo) Try(() => gm.SetScene(GameManager.Scene.FrontDesk));
            VoteWindow.SetHidden(false);
        }

        private static void Try(Action a)
        {
            try { a(); }
            catch (Exception e) { Plugin.Log.LogWarning("Dress view: " + e.Message); }
        }
    }
}
