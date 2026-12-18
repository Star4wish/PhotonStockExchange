using System;
using System.Collections.Generic;
using DSPCore;
using UnityEngine;
using UnityEngine.UI;

namespace StockExchange
{
    /// <summary>
    /// 行情窗口（默认 Alt+3）：DSPCore 通用 UI 重制版。
    /// 当前星系基准价 / 税后买卖价 / 光子兑换 / 期号税率 + 全星系最便宜与最贵排行；
    /// 排行里的星系名是真正的 UGUI 按钮，点击切换星图导航线（不再手写矩形命中）。
    /// </summary>
    internal sealed class MarketWindow : UiWindow
    {
        internal static MarketWindow Current;

        private const float WindowW = 560f;
        private const float WindowH = 398f;
        private const int RankCount = 6;
        private const int RankRowsPerColumn = 3;
        private const float RankLeft = 16f;
        private const float RankRowH = 23f;

        private Text _starLine;
        private Text _baseLine;
        private Text _quoteLine;
        private Text _photonLine;
        private Text _epochLine;
        private Text _cheapHeader;
        private Text _dearHeader;
        private Text _footerHint;

        private readonly Button[] _cheapRows = new Button[RankCount];
        private readonly Text[] _cheapPrices = new Text[RankCount];
        private readonly StarData[] _cheapTargets = new StarData[RankCount];
        private readonly Button[] _dearRows = new Button[RankCount];
        private readonly Text[] _dearPrices = new Text[RankCount];
        private readonly StarData[] _dearTargets = new StarData[RankCount];

        private readonly List<StarData> _cheapestStars = new List<StarData>();
        private readonly List<double> _cheapestPrices = new List<double>();
        private readonly List<StarData> _dearestStars = new List<StarData>();
        private readonly List<double> _dearestPrices = new List<double>();

        private bool _hasSnapshot;
        private long _lastSignature = long.MinValue;

        /// <summary>行情面板是热键开关的独立悬浮窗：不随原版功能窗口的 ShutAllFunctionWindow 关闭（与旧版 IMGUI 行为一致）。</summary>
        public override bool IsWindowFunctional()
        {
            return false;
        }

        internal static MarketWindow EnsureCreated()
        {
            if (Current != null && !Current.destroyed)
            {
                return Current;
            }
            if (!UiRuntime.CanCreateWindows())
            {
                return null;
            }
            MarketWindow win = UiWindowManager.CreateWindow<MarketWindow>(
                "stockexchange-market-window",
                L10N.T("光子证券交易所 · 行情", "Photon Stock Exchange · Market"));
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
            MarketWindow win = Current;
            if (win == null || win.destroyed || !win.active)
            {
                return false;
            }
            win.Close();
            return true;
        }

        internal static void Destroy()
        {
            MarketWindow win = Current;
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

        /// <summary>首次创建时放在屏幕左上角（与旧版 IMGUI 面板同位置）；之后保留玩家拖动的位置。</summary>
        private void PlaceInitial()
        {
            try
            {
                RectTransform root = GetComponent<RectTransform>();
                RectTransform parent = root.parent as RectTransform;
                GetParentSize(parent, out float pw, out float ph);
                root.anchoredPosition = new Vector2(
                    -pw * 0.5f + WindowW * 0.5f + 16f,
                    ph * 0.5f - WindowH * 0.5f - 16f);
            }
            catch (Exception e)
            {
                Plugin.LogError("place market window failed", e);
            }
        }

        internal static void GetParentSize(RectTransform parent, out float width, out float height)
        {
            width = parent != null ? parent.rect.width : 1920f;
            height = parent != null ? parent.rect.height : 1080f;
            if (width <= 1f)
            {
                width = 1920f;
            }
            if (height <= 1f)
            {
                height = 1080f;
            }
        }

        protected override void _OnCreate()
        {
            try
            {
                RectTransform root = GetComponent<RectTransform>();
                // 先定窗口尺寸，再构建内容（所有子控件坐标相对 root 左上角）。
                root.sizeDelta = new Vector2(WindowW, WindowH);
                float contentW = WindowW - 32f;

                _starLine = UiPageLayout.AddCenteredText(root, string.Empty, 15, UiTextTone.Body,
                    TextAnchor.MiddleLeft, 16f, 46f, contentW, 22f, "market-star-line");
                _baseLine = UiPageLayout.AddCenteredText(root, string.Empty, 14, UiTextTone.Body,
                    TextAnchor.MiddleLeft, 16f, 69f, contentW, 20f, "market-base-line");
                _quoteLine = UiPageLayout.AddCenteredText(root, string.Empty, 14, UiTextTone.Gold,
                    TextAnchor.MiddleLeft, 16f, 91f, contentW, 20f, "market-quote-line");
                _photonLine = UiPageLayout.AddCenteredText(root, string.Empty, 14, UiTextTone.Gold,
                    TextAnchor.MiddleLeft, 16f, 113f, contentW, 20f, "market-photon-line");
                _epochLine = UiPageLayout.AddCenteredText(root, string.Empty, 12, UiTextTone.Muted,
                    TextAnchor.MiddleLeft, 16f, 135f, contentW, 18f, "market-epoch-line");

                _cheapHeader = UiPageLayout.AddCenteredText(root, string.Empty, 13, UiTextTone.Accent,
                    TextAnchor.MiddleLeft, 16f, 161f, contentW, 20f, "market-cheap-header");
                CreateRankRows(root, "market-cheap", 184f, _cheapRows, _cheapPrices, _cheapTargets);

                _dearHeader = UiPageLayout.AddCenteredText(root, string.Empty, 13, UiTextTone.Accent,
                    TextAnchor.MiddleLeft, 16f, 262f, contentW, 20f, "market-dear-header");
                CreateRankRows(root, "market-dear", 285f, _dearRows, _dearPrices, _dearTargets);

                _footerHint = UiPageLayout.AddCenteredText(root, string.Empty, 12, UiTextTone.Muted,
                    TextAnchor.MiddleLeft, 16f, 364f, contentW, 18f, "market-footer-hint");
            }
            catch (Exception e)
            {
                Plugin.LogError("create market window failed", e);
            }
        }

        /// <summary>排行：2 列 × 3 行；每格 = 可点击的星系名（DSPCore 导航行）+ 右对齐价格文本。</summary>
        private static void CreateRankRows(RectTransform root, string prefix, float top,
            Button[] rows, Text[] prices, StarData[] targets)
        {
            float colW = (WindowW - 40f) * 0.5f;
            for (int i = 0; i < RankCount; i++)
            {
                int slot = i;
                int col = i / RankRowsPerColumn;
                int row = i % RankRowsPerColumn;
                float rx = RankLeft + col * colW;
                float ry = top + row * RankRowH;

                Button button = UiPageLayout.CreateNavRow(root, rx, ry, colW - 96f, RankRowH,
                    string.Empty, false, delegate { OnRankClicked(targets, slot); }, prefix + "-row-" + i);
                Text label = button != null ? button.GetComponentInChildren<Text>(true) : null;
                if (label != null)
                {
                    label.color = UiTextStyle.ResolveColor(UiTextTone.Accent);
                }
                rows[i] = button;

                prices[i] = UiPageLayout.AddCenteredText(root, string.Empty, 13, UiTextTone.Gold,
                    TextAnchor.MiddleRight, rx + colW - 92f, ry, 80f, RankRowH, prefix + "-price-" + i);
            }
        }

        private static void OnRankClicked(StarData[] targets, int slot)
        {
            if (targets == null || slot < 0 || slot >= targets.Length)
            {
                return;
            }
            ToggleNavigation(targets[slot]);
        }

        protected override void _OnOpen()
        {
            try
            {
                SetTitle(L10N.T("光子证券交易所 · 行情", "Photon Stock Exchange · Market"));
                Refresh(true);
            }
            catch (Exception e)
            {
                Plugin.LogError("market window open failed", e);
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
                Plugin.LogError("market window refresh failed", e);
            }
        }

        private void Refresh(bool force)
        {
            StarData star = GameMain.localStar;
            if (star == null || _starLine == null)
            {
                return;
            }
            long epoch = PriceService.GetEpoch();
            long signature = ComputeSignature(star, epoch);
            if (!force && _hasSnapshot && signature == _lastSignature)
            {
                return;
            }
            _hasSnapshot = true;
            _lastSignature = signature;

            double price = PriceService.GetPriceAt(star, epoch);
            double prev = PriceService.GetPriceAt(star, epoch - 1);
            double change = prev > 0.0001 ? (price - prev) / prev * 100.0 : 0.0;
            double tax = Plugin.TaxRate.Value;
            PriceService.GetQuotes(price, out int sailsPerCoin, out double sailsPerCoinSold);

            SetText(_starLine, string.Format(L10N.T("当前星系：{0}", "Current system: {0}"), ShortName(star)));
            SetText(_baseLine, string.Format(
                L10N.T("基准价 1 币 = {0:0.00} 帆 ({1:+0.0;-0.0;0.0}%)", "Base price 1 coin = {0:0.00} sails ({1:+0.0;-0.0;0.0}%)"),
                price, change));
            SetText(_quoteLine, string.Format(
                L10N.T("税后 买币 {0} 帆 = 1 币 ｜ 卖币 1 币 = {1:0.000} 帆",
                    "After tax  buy {0} sails = 1 coin  |  sell 1 coin = {1:0.000} sails"),
                sailsPerCoin, sailsPerCoinSold));
            SetText(_photonLine, L10N.T("兑换光子 1 币 = 1 光子（不计税）", "Photon exchange: 1 coin = 1 photon (tax free)"));
            SetText(_epochLine, string.Format(
                L10N.T("第 {0} 期 ｜ 每 {1} 分钟刷新 ｜ 税率 {2:0.0}%", "Epoch {0}  |  refresh every {1} min  |  tax {2:0.0}%"),
                epoch, Plugin.PricePeriodMinutes.Value, tax * 100.0));
            SetText(_cheapHeader, L10N.T("最便宜星系（适合买入能量币，然后运到贵星系卖出）",
                "Cheapest systems (buy coins here, sell elsewhere)"));
            SetText(_dearHeader, L10N.T("最贵星系（适合卖出能量币）", "Dearest systems (sell coins here)"));
            SetText(_footerHint, L10N.T("点击星系名称可在星图上添加/取消导航线",
                "Click a system name to toggle its navigation marker"));

            RebuildRanking(epoch);
            ApplyRanking(_cheapRows, _cheapPrices, _cheapTargets, _cheapestStars, _cheapestPrices);
            ApplyRanking(_dearRows, _dearPrices, _dearTargets, _dearestStars, _dearestPrices);
        }

        private static long ComputeSignature(StarData star, long epoch)
        {
            long h = Mix(0, epoch);
            h = Mix(h, star.index);
            h = Mix(h, BitConverter.DoubleToInt64Bits(Plugin.BasePrice.Value));
            h = Mix(h, BitConverter.DoubleToInt64Bits(Plugin.RegionSpread.Value));
            h = Mix(h, BitConverter.DoubleToInt64Bits(Plugin.Volatility.Value));
            h = Mix(h, BitConverter.DoubleToInt64Bits(Plugin.TaxRate.Value));
            h = Mix(h, Plugin.PricePeriodMinutes.Value);
            h = Mix(h, Plugin.PhotonCoinCost.Value);
            GalaxyData galaxy = GameMain.galaxy;
            h = Mix(h, galaxy != null ? galaxy.starCount : 0);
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

        private void RebuildRanking(long epoch)
        {
            _cheapestStars.Clear();
            _cheapestPrices.Clear();
            _dearestStars.Clear();
            _dearestPrices.Clear();

            GalaxyData galaxy = GameMain.galaxy;
            if (galaxy == null || galaxy.stars == null)
            {
                return;
            }
            int count = galaxy.starCount;
            for (int i = 0; i < count; i++)
            {
                StarData s = galaxy.stars[i];
                if (s == null)
                {
                    continue;
                }
                double p = PriceService.GetPriceAt(s, epoch);
                InsertSorted(s, p, _cheapestStars, _cheapestPrices, true);
                InsertSorted(s, p, _dearestStars, _dearestPrices, false);
            }
        }

        private static void InsertSorted(StarData star, double price, List<StarData> stars, List<double> prices, bool ascending)
        {
            int pos = prices.Count;
            for (int i = 0; i < prices.Count; i++)
            {
                bool better = ascending ? price < prices[i] : price > prices[i];
                if (better)
                {
                    pos = i;
                    break;
                }
            }
            if (pos >= RankCount)
            {
                return;
            }
            prices.Insert(pos, price);
            stars.Insert(pos, star);
            if (prices.Count > RankCount)
            {
                prices.RemoveAt(prices.Count - 1);
                stars.RemoveAt(stars.Count - 1);
            }
        }

        private static void ApplyRanking(Button[] rows, Text[] prices, StarData[] targets, List<StarData> stars, List<double> starPrices)
        {
            for (int i = 0; i < RankCount; i++)
            {
                bool has = i < stars.Count && stars[i] != null;
                targets[i] = has ? stars[i] : null;
                if (rows[i] != null)
                {
                    rows[i].gameObject.SetActive(has);
                }
                Text nameLabel = rows[i] != null ? rows[i].GetComponentInChildren<Text>(true) : null;
                if (nameLabel != null)
                {
                    if (has)
                    {
                        nameLabel.text = string.Format("{0}. {1}", i + 1, ShortName(stars[i]));
                    }
                }
                if (prices[i] != null)
                {
                    prices[i].gameObject.SetActive(has);
                    if (has)
                    {
                        prices[i].text = starPrices[i].ToString("0.00");
                    }
                }
            }
        }

        /// <summary>点击排行里的星系名：在星图上给该星系添加/取消导航标记（与原版星图「导航」按钮语义一致）。</summary>
        private static void ToggleNavigation(StarData star)
        {
            try
            {
                Player player = GameMain.mainPlayer;
                if (player == null || player.navigation == null || star == null)
                {
                    return;
                }
                int astroId = star.astroId;
                if (astroId <= 0)
                {
                    return;
                }
                player.navigation.indicatorAstroId = player.navigation.indicatorAstroId == astroId ? 0 : astroId;
                Plugin.LogInfo("navigate star " + star.displayName + " -> " + astroId);
            }
            catch (Exception e)
            {
                Plugin.LogError("toggle navigation failed", e);
            }
        }

        internal static string ShortName(StarData star)
        {
            if (star == null)
            {
                return "?";
            }
            string name = star.displayName;
            if (string.IsNullOrEmpty(name))
            {
                name = star.name;
            }
            if (string.IsNullOrEmpty(name))
            {
                return "#" + star.index;
            }
            // 星系名可能很长，只显示前 6 个字。
            return name.Length <= 6 ? name : name.Substring(0, 6);
        }

        internal static void SetText(Text target, string value)
        {
            if (target != null && !string.Equals(target.text, value, StringComparison.Ordinal))
            {
                target.text = value;
            }
        }
    }
}
