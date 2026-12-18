using System;
using DSPCore;
using UnityEngine;
using UnityEngine.UI;

namespace StockExchange
{
    /// <summary>
    /// K 线窗口（默认 Alt+4）：DSPCore 通用 UI 重制版。
    /// 36 根 10 分钟蜡烛（开/高/低/收，红涨绿跌）+ 现价线 + 价格刻度 + 底栏说明。
    /// 图表由 DSPCore 的 UiPageLayout 平面控件（Image）组合绘制：网格、蜡烛、现价线都是 UGUI 子节点，
    /// 不再使用 IMGUI GUI.DrawTexture / 手工像素纹理。
    /// </summary>
    internal sealed class ChartWindow : UiWindow
    {
        internal static ChartWindow Current;

        private const float WindowW = 420f;
        private const float WindowH = 292f;
        private const float PlotX = 52f;
        private const float PlotY = 64f;
        private const float PlotW = WindowW - PlotX - 16f;
        private const float PlotH = 168f;
        private const int Periods = 36;
        private const int GridLines = 4;

        private static readonly Color UpColor = new Color(0.95f, 0.30f, 0.28f, 1f);
        private static readonly Color DownColor = new Color(0.30f, 0.85f, 0.45f, 1f);
        private static readonly Color NowLineColor = new Color(1f, 0.85f, 0.30f, 0.65f);
        private static readonly Color GridColor = new Color(1f, 1f, 1f, 0.10f);
        private static readonly Color PlotBackColor = new Color(0.03f, 0.05f, 0.08f, 0.60f);

        private readonly RectTransform[] _gridLines = new RectTransform[GridLines];
        private readonly Text[] _ticks = new Text[GridLines];
        private readonly RectTransform[] _wicks = new RectTransform[Periods];
        private readonly Image[] _wickImages = new Image[Periods];
        private readonly RectTransform[] _bodies = new RectTransform[Periods];
        private readonly Image[] _bodyImages = new Image[Periods];
        private RectTransform _nowLine;
        private Image _nowImage;
        private Text _footer;

        private bool _hasSnapshot;
        private long _lastSignature = long.MinValue;

        /// <summary>K 线面板是热键开关的独立悬浮窗：不随原版功能窗口的 ShutAllFunctionWindow 关闭（与旧版 IMGUI 行为一致）。</summary>
        public override bool IsWindowFunctional()
        {
            return false;
        }

        internal static ChartWindow EnsureCreated()
        {
            if (Current != null && !Current.destroyed)
            {
                return Current;
            }
            if (!UiRuntime.CanCreateWindows())
            {
                return null;
            }
            ChartWindow win = UiWindowManager.CreateWindow<ChartWindow>(
                "stockexchange-chart-window",
                L10N.T("光子证券交易所 · K 线", "Photon Stock Exchange · Chart"));
            if (win == null)
            {
                return null;
            }
            Current = win;
            win.PlaceInitial();
            return win;
        }

        internal static bool CloseIfOpen()
        {
            ChartWindow win = Current;
            if (win == null || win.destroyed || !win.active)
            {
                return false;
            }
            win.Close();
            return true;
        }

        internal static void Destroy()
        {
            ChartWindow win = Current;
            Current = null;
            if (win != null && !win.destroyed)
            {
                try
                {
                    win.Close();
                }
                catch
                {
                }
            }
        }

        /// <summary>首次创建时放在屏幕右上角（与旧版 IMGUI K 线面板同位置）；之后保留玩家拖动的位置。</summary>
        private void PlaceInitial()
        {
            try
            {
                RectTransform root = GetComponent<RectTransform>();
                RectTransform parent = root.parent as RectTransform;
                MarketWindow.GetParentSize(parent, out float pw, out float ph);
                root.anchoredPosition = new Vector2(
                    pw * 0.5f - WindowW * 0.5f - 16f,
                    ph * 0.5f - WindowH * 0.5f - 16f);
            }
            catch (Exception e)
            {
                Plugin.LogError("place chart window failed", e);
            }
        }

        protected override void _OnCreate()
        {
            try
            {
                RectTransform root = GetComponent<RectTransform>();
                root.sizeDelta = new Vector2(WindowW, WindowH);

                UiPageLayout.CreateFlatPanel(root, "chart-plot-bg", PlotX, PlotY, PlotW, PlotH,
                    PlotBackColor, showFrame: true, frameColor: UiPageLayout.CardBorderColor);

                for (int g = 0; g < GridLines; g++)
                {
                    float gy = PlotY + PlotH * g / (GridLines - 1f);
                    _gridLines[g] = UiPageLayout.AddHorizontalDivider(root, PlotX, gy, PlotW, GridColor, 1f, "chart-grid-" + g);
                    _ticks[g] = UiPageLayout.AddCenteredText(root, string.Empty, 12, UiTextTone.Muted,
                        TextAnchor.MiddleRight, 4f, gy - 9f, 44f, 18f, "chart-tick-" + g);
                }

                for (int i = 0; i < Periods; i++)
                {
                    _wicks[i] = UiPageLayout.CreateFlatPanel(root, "chart-wick-" + i, 0f, 0f, 1.5f, 1f, new Color(1f, 1f, 1f, 0f));
                    _wickImages[i] = _wicks[i].GetComponent<Image>();
                    _bodies[i] = UiPageLayout.CreateFlatPanel(root, "chart-body-" + i, 0f, 0f, 1f, 1f, new Color(1f, 1f, 1f, 0f));
                    _bodyImages[i] = _bodies[i].GetComponent<Image>();
                }

                _nowLine = UiPageLayout.CreateFlatPanel(root, "chart-now-line", PlotX, PlotY, PlotW, 1f, NowLineColor);
                _nowImage = _nowLine.GetComponent<Image>();

                _footer = UiPageLayout.AddCenteredText(root, string.Empty, 12, UiTextTone.Muted,
                    TextAnchor.MiddleLeft, 16f, 248f, WindowW - 32f, 18f, "chart-footer");
            }
            catch (Exception e)
            {
                Plugin.LogError("create chart window failed", e);
            }
        }

        protected override void _OnOpen()
        {
            try
            {
                Refresh(true);
            }
            catch (Exception e)
            {
                Plugin.LogError("chart window open failed", e);
            }
        }

        protected override void _OnUpdate()
        {
            try
            {
                Refresh(false);
            }
            catch (Exception e)
            {
                Plugin.LogError("chart window refresh failed", e);
            }
        }

        private void Refresh(bool force)
        {
            StarData star = GameMain.localStar;
            if (star == null || _footer == null)
            {
                return;
            }
            long epochNow = PriceService.GetEpoch();
            long signature = ComputeSignature(star, epochNow);
            if (!force && _hasSnapshot && signature == _lastSignature)
            {
                return;
            }
            _hasSnapshot = true;
            _lastSignature = signature;

            SetTitle(L10N.T("光子证券交易所 · K 线 · ", "Photon Exchange · Chart · ") + MarketWindow.ShortName(star));

            double priceNow = PriceService.GetPriceAtContinuous(star, epochNow);
            double[] open = new double[Periods];
            double[] close = new double[Periods];
            double[] high = new double[Periods];
            double[] low = new double[Periods];
            double min = double.MaxValue;
            double max = double.MinValue;
            for (int i = 0; i < Periods; i++)
            {
                double baseEpoch = epochNow - (Periods - 1 - i);
                open[i] = PriceService.GetPriceAtContinuous(star, baseEpoch);
                close[i] = PriceService.GetPriceAtContinuous(star, baseEpoch + 0.999);
                high[i] = Math.Max(open[i], close[i]);
                low[i] = Math.Min(open[i], close[i]);
                for (int k = 1; k < 8; k++)
                {
                    double p = PriceService.GetPriceAtContinuous(star, baseEpoch + k / 8.0);
                    if (p > high[i])
                    {
                        high[i] = p;
                    }
                    if (p < low[i])
                    {
                        low[i] = p;
                    }
                }
                if (low[i] < min)
                {
                    min = low[i];
                }
                if (high[i] > max)
                {
                    max = high[i];
                }
            }

            double pad = Math.Max(0.02, (max - min) * 0.08);
            min -= pad;
            max += pad;

            for (int g = 0; g < GridLines; g++)
            {
                double v = max - (max - min) * g / (GridLines - 1.0);
                MarketWindow.SetText(_ticks[g], v.ToString("0.00"));
            }

            double step = PlotW / (double)Periods;
            double bodyW = Math.Max(3f, step * 0.55f);
            for (int i = 0; i < Periods; i++)
            {
                double cx = PlotX + i * step + step * 0.5;
                bool up = close[i] >= open[i];
                Color color = up ? UpColor : DownColor;

                float yHigh = PriceToY(high[i], min, max, PlotY, PlotH);
                float yLow = PriceToY(low[i], min, max, PlotY, PlotH);
                SetShape(_wicks[i], _wickImages[i], (float)cx - 0.75f, yHigh, 1.5f, Math.Max(1f, yLow - yHigh), color);

                float yOpen = PriceToY(open[i], min, max, PlotY, PlotH);
                float yClose = PriceToY(close[i], min, max, PlotY, PlotH);
                float top = Math.Min(yOpen, yClose);
                float bh = Math.Max(1.5f, Math.Abs(yClose - yOpen));
                SetShape(_bodies[i], _bodyImages[i], (float)cx - (float)bodyW * 0.5f, top, (float)bodyW, bh, color);
            }

            float yNow = PriceToY(priceNow, min, max, PlotY, PlotH);
            SetShape(_nowLine, _nowImage, PlotX, yNow, PlotW, 1f, NowLineColor);

            MarketWindow.SetText(_footer, string.Format(
                L10N.T("现价 {0:0.00} ｜ 每格 {1} 分钟 ｜ 红涨绿跌 ｜ 共 {2} 格", "Now {0:0.00} | {1} min/bar | red up, green down | {2} bars"),
                priceNow, Math.Max(1, Plugin.PricePeriodMinutes.Value), Periods));
        }

        private static long ComputeSignature(StarData star, long epoch)
        {
            long h = Mix(0, epoch);
            h = Mix(h, star.index);
            h = Mix(h, BitConverter.DoubleToInt64Bits(Plugin.BasePrice.Value));
            h = Mix(h, BitConverter.DoubleToInt64Bits(Plugin.RegionSpread.Value));
            h = Mix(h, BitConverter.DoubleToInt64Bits(Plugin.Volatility.Value));
            h = Mix(h, Plugin.PricePeriodMinutes.Value);
            return h;
        }

        private static long Mix(long h, long v)
        {
            unchecked
            {
                h ^= v + unchecked((long)0x9e3779b97f4a7c15UL) + (h << 6) + (h >> 2);
                return h;
            }
        }

        private static float PriceToY(double price, double min, double max, float plotTop, float plotH)
        {
            if (max - min < 1e-9)
            {
                return plotTop + plotH * 0.5f;
            }
            double t = (price - min) / (max - min);
            return (float)(plotTop + plotH * (1.0 - t));
        }

        private static void SetShape(RectTransform rt, Image image, float left, float top, float width, float height, Color color)
        {
            if (rt == null)
            {
                return;
            }
            UiRectTransformUtils.NormalizeRectWithTopLeft(rt, left, top, rt.parent);
            rt.sizeDelta = new Vector2(width, height);
            if (image != null)
            {
                image.color = color;
            }
        }
    }
}
