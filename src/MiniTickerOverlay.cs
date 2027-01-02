using System;
using DSPCore;
using UnityEngine;
using UnityEngine.UI;

namespace StockExchange
{
    /// <summary>
    /// 迷你盯盘浮条（320×88）：可选常驻浮窗（IsWindowFunctional => false，按 E 不关闭）。
    /// 显示关注/本星系名称、期号倒计时、现价/涨跌幅、税后买卖价、全星系最高卖价参考及 72×34 迷你走势折线。
    /// </summary>
    internal sealed class MiniTickerOverlay : UiWindow
    {
        internal static MiniTickerOverlay Current;

        private const float WindowW = 320f;
        private const float WindowH = 88f;
        private const int SparkPoints = 16;
        private const float SparkW = 72f;
        private const float SparkH = 34f;

        private Text _priceText;
        private Text _subText;
        private Text _bestSellText;
        private UiFlatButton _expandBtn;
        private readonly RectTransform[] _segments = new RectTransform[SparkPoints - 1];
        private readonly Image[] _segmentImages = new Image[SparkPoints - 1];
        private RectTransform _nowLine;
        private readonly double[] _samples = new double[SparkPoints];

        private bool _hasSnapshot;
        private long _lastSignature = long.MinValue;

        public override bool IsWindowFunctional() => false;

        internal static MiniTickerOverlay EnsureCreated()
        {
            if (Current != null && !Current.destroyed) return Current;
            if (!UiRuntime.CanCreateWindows()) return null;
            var win = Plugin.Mod.CreateWindow<MiniTickerOverlay>(
                "stockexchange-mini-ticker",
                L10N.T("盯盘浮条", "Mini Ticker"));
            if (win == null) return null;
            Current = win;
            win.PlaceInitial();
            return win;
        }

        internal static void CloseAndInvalidate()
        {
            if (Current != null && !Current.destroyed)
            {
                Current._hasSnapshot = false;
                if (Current.active) Current.Close();
            }
        }

        internal static void DestroyInstance()
        {
            var win = Current;
            Current = null;
            if (win != null && !win.destroyed)
            {
                try { win.Close(); } catch { }
            }
        }

        internal void ForceRefresh()
        {
            _hasSnapshot = false;
            Refresh(force: true);
        }

        private void PlaceInitial()
        {
            try
            {
                RectTransform root = GetComponent<RectTransform>();
                RectTransform parent = root.parent as RectTransform;
                UiRuntime.GetParentSize(parent, out float pw, out _);
                UiRuntime.ClampAndPlaceWindow(root, WindowW, WindowH, pw - WindowW - 16f, 16f);
            }
            catch (Exception e)
            {
                Plugin.LogError("place mini ticker failed", e);
            }
        }

        protected override void _OnCreate()
        {
            try
            {
                RectTransform root = GetComponent<RectTransform>();
                root.sizeDelta = new Vector2(WindowW, WindowH);

                _expandBtn = Ui.FlatButton(root, WindowW - 58f, 16f, "↗", UiRuntime.ToggleTerminalWindow, 12, "ticker-expand");
                if (_expandBtn != null)
                {
                    _expandBtn.WithSize(24f, 20f);
                    StockUi.NormalizeTopLeft(_expandBtn, WindowW - 58f, 8f);
                    _expandBtn.RectTrans.WithLayoutId("ticker-expand");
                }

                _priceText = StockUi.AddText(root, 10f, 38f, 218f, 20f, string.Empty, 15,
                    StockPalette.Gold, TextAnchor.MiddleLeft, "ticker-price");
                _subText = StockUi.AddText(root, 10f, 58f, 218f, 14f, string.Empty, 11,
                    StockPalette.Muted, TextAnchor.MiddleLeft, "ticker-sub");
                _bestSellText = StockUi.AddText(root, 10f, 71f, 218f, 14f, string.Empty, 11,
                    StockPalette.Accent, TextAnchor.MiddleLeft, "ticker-best");

                // 右侧 72×34 迷你折线框
                var plot = StockUi.CreateFlatPanel(root, WindowW - SparkW - 12f, 42f, SparkW, SparkH, "ticker-spark",
                    new Color(0.03f, 0.05f, 0.08f, 0.72f), showFrame: true, frameColor: StockPalette.CardBorder);
                plot.WithLayoutId("ticker-spark");

                for (int i = 0; i < SparkPoints - 1; i++)
                {
                    var seg = StockUi.CreateFlatPanel(plot, 0f, 0f, 1f, 1.5f, "ticker-seg-" + i,
                        new Color(0.35f, 0.78f, 0.93f, 1f), showFrame: false, frameColor: null);
                    seg.pivot = new Vector2(0f, 0.5f);
                    _segments[i] = seg;
                    _segmentImages[i] = seg.GetComponent<Image>();
                }
                _nowLine = StockUi.CreateFlatPanel(plot, 0f, SparkH * 0.5f, SparkW, 1f, "ticker-now",
                    new Color(0.92f, 0.63f, 0.24f, 0.6f), showFrame: false, frameColor: null);
                StockUi.StripBloom(this);
            }
            catch (Exception e)
            {
                Plugin.LogError("create mini ticker failed", e);
            }
        }

        protected override void _OnOpen()
        {
            Refresh(force: true);
            StockUi.StripBloom(this);
        }
        protected override void _OnUpdate() => Refresh(force: false);

        private void Refresh(bool force)
        {
            StarData star = UiRuntime.ResolvePinnedOrLocalStar();
            if (star == null || _priceText == null) return;

            long epoch = PriceService.GetEpoch();
            double countdown = PriceService.GetSecondsUntilNextEpoch();
            int galaxySeed = GameMain.galaxy != null ? GameMain.galaxy.seed : 0;
            long sig = UiRuntime.Mix(0, galaxySeed);
            sig = UiRuntime.Mix(sig, star.index);
            sig = UiRuntime.Mix(sig, star.seed);
            sig = UiRuntime.Mix(sig, epoch);
            sig = UiRuntime.Mix(sig, (int)Math.Ceiling(countdown));
            sig = UiRuntime.Mix(sig, ExchangeState.ImpactRevision);
            sig = UiRuntime.Mix(sig, UiRuntime.CurrentLanguageRevision);

            if (!force && _hasSnapshot && sig == _lastSignature) return;
            _hasSnapshot = true;
            _lastSignature = sig;

            SetTitle($"{UiRuntime.StarDisplayName(star, 9)} · #{epoch} ({UiRuntime.FormatCountdown(countdown)})");

            double price = PriceService.GetPriceAt(star, epoch);
            double prev = PriceService.GetPriceAt(star, epoch - 1);
            double pct = prev > 1e-5 ? (price - prev) / prev * 100.0 : 0.0;
            PriceService.GetQuotes(price, out double buyCost, out double sellYield);

            UiRuntime.SetText(_priceText, $"{price:0.00}  ({pct:+0.0;-0.0;0.0}%)");
            StockPalette.Apply(_priceText, pct >= 0 ? StockTone.Warning : StockTone.Positive);
            UiRuntime.SetText(_subText, string.Format(
                L10N.T("买 {0:0.000} · 卖 {1:0.000} 帆/币", "Buy {0:0.000} · Sell {1:0.000}"),
                buyCost, sellYield));

            // 查找全星系最高卖价参考
            StarData bestStar = null;
            double bestPrice = -1.0;
            var galaxy = GameMain.galaxy;
            if (galaxy != null && galaxy.stars != null)
            {
                for (int i = 0; i < galaxy.starCount; i++)
                {
                    var s = galaxy.stars[i];
                    if (s == null) continue;
                    double p = PriceService.GetPriceAt(s, epoch);
                    if (p > bestPrice)
                    {
                        bestPrice = p;
                        bestStar = s;
                    }
                }
            }
            if (bestStar != null)
            {
                UiRuntime.SetText(_bestSellText, string.Format(
                    L10N.T("最高卖：{0} {1:0.00}", "High: {0} {1:0.00}"),
                    UiRuntime.StarDisplayName(bestStar, 8), bestPrice));
            }

            // 更新迷你走势折线（复用 _samples）
            double min = double.MaxValue;
            double max = double.MinValue;
            for (int i = 0; i < SparkPoints; i++)
            {
                double p = PriceService.GetPriceAtContinuous(star, epoch - (SparkPoints - 1 - i));
                _samples[i] = p;
                if (p < min) min = p;
                if (p > max) max = p;
            }
            double pad = Math.Max(0.02, (max - min) * 0.12);
            min -= pad;
            max += pad;
            double span = Math.Max(1e-5, max - min);

            float stepX = (SparkW - 4f) / (SparkPoints - 1f);
            for (int i = 0; i < SparkPoints - 1; i++)
            {
                float x1 = 2f + i * stepX;
                float y1 = 2f + (float)((1.0 - (_samples[i] - min) / span) * (SparkH - 4f));
                float x2 = 2f + (i + 1) * stepX;
                float y2 = 2f + (float)((1.0 - (_samples[i + 1] - min) / span) * (SparkH - 4f));
                float dx = x2 - x1;
                float dy = -(y2 - y1); // top-down -> Unity Y-up angle
                float len = Mathf.Sqrt(dx * dx + dy * dy);
                float angle = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;

                var seg = _segments[i];
                if (seg != null)
                {
                    seg.anchoredPosition = new Vector2(x1, -y1);
                    seg.sizeDelta = new Vector2(Math.Max(1f, len), 1.5f);
                    seg.localRotation = Quaternion.Euler(0f, 0f, angle);
                }
            }
            if (_nowLine != null)
            {
                float yNow = 2f + (float)((1.0 - (price - min) / span) * (SparkH - 4f));
                StockUi.NormalizeTopLeft(_nowLine, 0f, yNow);
            }
        }
    }
}
