using UnityEngine;

namespace DressmakerVersus
{
    /// <summary>
    /// Keeps a must-have bar (the game's prefab, scaled down to our row height) exactly as wide as its row, whenever
    /// the row changes size: a card resized to fit the studio's arrows, another screen resolution, a window resize.
    /// </summary>
    internal sealed class BarFit : MonoBehaviour
    {
        private RectTransform _bar;
        private float _scale, _height;

        public void Init(RectTransform bar, float scale, float height)
        {
            _bar = bar;
            _scale = scale;
            _height = height;
            Fit();
        }

        private void OnRectTransformDimensionsChange() => Fit();
        private void LateUpdate() => Fit();

        private void Fit()
        {
            if (_bar == null || _scale <= 0) return;
            float w = ((RectTransform)transform).rect.width;
            if (w <= 1) return;
            float want = w / _scale;
            if (Mathf.Abs(_bar.sizeDelta.x - want) > 0.25f) _bar.sizeDelta = new Vector2(want, _height);
        }
    }
}
