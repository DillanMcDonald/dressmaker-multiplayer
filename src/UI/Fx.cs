using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Random = UnityEngine.Random;

namespace DressmakerVersus
{
    /// <summary>
    /// Themed one-shot animations: the cloth wipe between rounds, confetti, the winner pop and staggered fades.
    /// Everything runs on Plugin.Instance in unscaled time and tolerates its targets being destroyed mid-way.
    /// </summary>
    internal static class Fx
    {
        private static readonly Color Cloth = new Color(0.949f, 0.906f, 0.827f);
        private static readonly Color Hem = new Color(0.898f, 0.835f, 0.737f);
        private static readonly Color[] Palette =
        {
            new Color(0.831f, 0.561f, 0.580f), // dusty rose
            new Color(0.875f, 0.690f, 0.278f), // mustard
            new Color(0.290f, 0.580f, 0.565f), // teal
            new Color(0.976f, 0.945f, 0.875f), // cream
            Theme.Accent,
        };

        private const float SlideTime = 0.45f, HoldTime = 1.1f, QueuedHoldTime = 0.4f, TextFade = 0.3f;

        // ---- wipe ----

        private struct WipeJob { public string Title, Subtitle; public Action AtMidpoint; }

        private static readonly Queue<WipeJob> Pending = new Queue<WipeJob>();
        private static Canvas _wipe;
        private static RectTransform _sheet;
        private static CanvasGroup _words;
        private static TMP_Text _title, _subtitle;
        private static bool _wiping;

        /// <summary>
        /// Slide a cloth sheet over the screen, run atMidpoint while it covers everything, show the title, then slide
        /// it away. Calls made during a wipe are queued and handled under the same cover, so the screen never sticks.
        /// </summary>
        public static void Wipe(string title, string subtitle, Action atMidpoint)
        {
            if (!Theme.Ready) { Run(atMidpoint); return; } // no templates to draw with: just do the work
            Pending.Enqueue(new WipeJob { Title = title, Subtitle = subtitle, AtMidpoint = atMidpoint });
            if (_wiping) return;
            _wiping = true;
            Plugin.Instance.StartCoroutine(WipeRoutine());
        }

        private static IEnumerator WipeRoutine()
        {
            try
            {
                if (_wipe == null) BuildWipe();
                _wipe.gameObject.SetActive(true);
                _words.alpha = 0;
                float width = Width();
                _sheet.anchoredPosition = new Vector2(-width, 0);
                for (float t = 0; t < SlideTime; t += Time.unscaledDeltaTime)
                {
                    float k = 1 - t / SlideTime;
                    _sheet.anchoredPosition = new Vector2(-width * k * k * k * k, 0);
                    yield return null;
                }
                _sheet.anchoredPosition = Vector2.zero;

                while (Pending.Count > 0)
                {
                    var job = Pending.Dequeue();
                    Run(job.AtMidpoint);
                    _title.text = job.Title ?? "";
                    _subtitle.text = job.Subtitle ?? "";
                    _subtitle.gameObject.SetActive(!string.IsNullOrEmpty(job.Subtitle));
                    float hold = Pending.Count > 0 ? QueuedHoldTime : HoldTime;
                    for (float t = 0; t < hold; t += Time.unscaledDeltaTime)
                    {
                        _words.alpha = Mathf.Clamp01(t / TextFade);
                        yield return null;
                    }
                    if (Pending.Count > 0) _words.alpha = 0;
                }

                width = Width();
                for (float t = 0; t < SlideTime; t += Time.unscaledDeltaTime)
                {
                    float k = t / SlideTime;
                    _sheet.anchoredPosition = new Vector2(width * k * k * k * k, 0);
                    yield return null;
                }
            }
            finally
            {
                while (Pending.Count > 0) Run(Pending.Dequeue().AtMidpoint); // only if the wipe broke: never drop work
                if (_wipe != null) _wipe.gameObject.SetActive(false);
                _wiping = false;
            }
        }

        private static void Run(Action a)
        {
            try { a?.Invoke(); }
            catch (Exception e) { Plugin.Log.LogError("Wipe midpoint failed: " + e); }
        }

        private static float Width()
        {
            float w = ((RectTransform)_wipe.transform).rect.width;
            return w > 1 ? w : Screen.width / Mathf.Max(0.01f, _wipe.scaleFactor);
        }

        private static void BuildWipe()
        {
            _wipe = Theme.Canvas("DressmakerVersus.Wipe", 130, persistent: true);

            _sheet = Theme.NewRect("Sheet", _wipe.transform);
            Theme.Stretch(_sheet);
            var cloth = _sheet.gameObject.AddComponent<Image>();
            cloth.color = Cloth;
            cloth.raycastTarget = true; // swallow clicks while covered

            // Darker hem along the leading (right) edge, with a running stitch down it.
            var hem = Theme.NewRect("Hem", _sheet).gameObject.AddComponent<Image>();
            var hemRt = hem.rectTransform;
            hemRt.anchorMin = new Vector2(1, 0);
            hemRt.anchorMax = Vector2.one;
            hemRt.pivot = new Vector2(1, 0.5f);
            hemRt.sizeDelta = new Vector2(72, 0);
            hemRt.anchoredPosition = Vector2.zero;
            hem.color = Hem;
            hem.raycastTarget = false;

            var stitchInk = new Color(Theme.Ink.r, Theme.Ink.g, Theme.Ink.b, 0.7f);
            for (int i = 0; i < 48; i++) // 40px pitch covers tall aspect ratios; the excess sits off-screen
            {
                var s = Theme.NewRect("Stitch", hemRt).gameObject.AddComponent<Image>();
                Theme.Pin(s.rectTransform, new Vector2(0.5f, 1), new Vector2(0, -12 - i * 40));
                s.rectTransform.sizeDelta = new Vector2(8, 24);
                s.color = stitchInk;
                s.raycastTarget = false;
            }

            var words = Theme.NewRect("Words", _sheet);
            Theme.Stretch(words);
            _words = words.gameObject.AddComponent<CanvasGroup>();
            _words.blocksRaycasts = false;
            _title = Theme.Text(words, "", 96, align: TextAlignmentOptions.Center, fit: true);
            Place(_title.rectTransform, 50, 160);
            _subtitle = Theme.Text(words, "", 40, align: TextAlignmentOptions.Center, fit: true);
            _subtitle.color = Theme.ButtonInk;
            Place(_subtitle.rectTransform, -70, 80);
        }

        /// <summary>Horizontally centred band, inset from the hem, at a vertical offset from the middle.</summary>
        private static void Place(RectTransform rt, float y, float height)
        {
            rt.anchorMin = new Vector2(0, 0.5f);
            rt.anchorMax = new Vector2(1, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(120, y - height / 2);
            rt.offsetMax = new Vector2(-120, y + height / 2);
        }

        // ---- confetti ----

        /// <summary>Burst of falling, spinning paper scraps over area (~3s), cleaned up afterwards.</summary>
        public static void Confetti(RectTransform area, int count = 90)
        {
            if (area == null || count <= 0) return;
            Plugin.Instance.StartCoroutine(ConfettiRoutine(area, count));
        }

        private static IEnumerator ConfettiRoutine(RectTransform area, int count)
        {
            const float life = 3f, fade = 0.6f, gravity = 700f, drag = 0.6f;
            var rect = area.rect;
            var pieces = new RectTransform[count];
            var images = new Image[count];
            var vel = new Vector2[count];
            var spin = new float[count];
            var phase = new float[count];
            var colours = new Color[count];

            for (int i = 0; i < count; i++)
            {
                var rt = Theme.NewRect("Confetti", area);
                rt.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(Random.Range(6f, 14f), Random.Range(10f, 22f));
                rt.anchoredPosition = new Vector2(
                    Random.Range(rect.xMin, rect.xMax) - rect.center.x,
                    rect.yMax - rect.center.y + Random.Range(10f, 160f));
                rt.localRotation = Quaternion.Euler(0, 0, Random.Range(0f, 360f));
                var img = rt.gameObject.AddComponent<Image>();
                img.raycastTarget = false;
                img.color = colours[i] = Palette[Random.Range(0, Palette.Length)];
                pieces[i] = rt;
                images[i] = img;
                vel[i] = new Vector2(Random.Range(-140f, 140f), Random.Range(-60f, 220f));
                spin[i] = Random.Range(-540f, 540f);
                phase[i] = Random.Range(0f, Mathf.PI * 2);
            }

            for (float t = 0; t < life; t += Time.unscaledDeltaTime)
            {
                if (area == null) yield break; // pieces went with it
                float dt = Time.unscaledDeltaTime;
                float alpha = Mathf.Clamp01((life - t) / fade);
                float damp = Mathf.Exp(-drag * dt);
                for (int i = 0; i < count; i++)
                {
                    var rt = pieces[i];
                    if (rt == null) continue;
                    vel[i].y -= gravity * dt;
                    vel[i] *= damp;
                    float sway = Mathf.Sin(t * 4f + phase[i]) * 60f;
                    rt.anchoredPosition += new Vector2((vel[i].x + sway) * dt, vel[i].y * dt);
                    rt.localRotation = Quaternion.Euler(0, 0, rt.localEulerAngles.z + spin[i] * dt);
                    var c = colours[i];
                    c.a = alpha;
                    images[i].color = c;
                }
                yield return null;
            }

            for (int i = 0; i < count; i++)
                if (pieces[i] != null) UnityEngine.Object.Destroy(pieces[i].gameObject);
        }

        // ---- reveals ----

        /// <summary>Hide t now; after delay grow it to 1.12 and settle back to 1 (~0.5s).</summary>
        public static void Pop(Transform t, float delay = 0f)
        {
            if (t == null) return;
            t.localScale = Vector3.zero;
            Plugin.Instance.StartCoroutine(PopRoutine(t, delay));
        }

        private static IEnumerator PopRoutine(Transform tr, float delay)
        {
            const float grow = 0.3f, settle = 0.2f, peak = 1.12f;
            if (delay > 0) yield return new WaitForSecondsRealtime(delay);
            for (float t = 0; t < grow + settle; t += Time.unscaledDeltaTime)
            {
                if (tr == null) yield break;
                float s;
                if (t < grow) { float k = 1 - t / grow; s = peak * (1 - k * k * k); }
                else { float k = (t - grow) / settle; s = Mathf.Lerp(peak, 1, k * k * (3 - 2 * k)); }
                tr.localScale = new Vector3(s, s, 1);
                yield return null;
            }
            if (tr != null) tr.localScale = Vector3.one;
        }

        /// <summary>Set g transparent now, then fade it in after delay (for revealing rows one by one).</summary>
        public static void FadeIn(CanvasGroup g, float delay, float duration = 0.35f)
        {
            if (g == null) return;
            g.alpha = 0;
            Plugin.Instance.StartCoroutine(FadeRoutine(g, delay, duration));
        }

        private static IEnumerator FadeRoutine(CanvasGroup g, float delay, float duration)
        {
            if (delay > 0) yield return new WaitForSecondsRealtime(delay);
            for (float t = 0; t < duration; t += Time.unscaledDeltaTime)
            {
                if (g == null) yield break;
                g.alpha = t / duration;
                yield return null;
            }
            if (g != null) g.alpha = 1;
        }
    }
}
