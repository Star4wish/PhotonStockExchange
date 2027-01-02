using System;
using System.Collections.Generic;
using DSPCore;
using UnityEngine;
using UnityEngine.UI;

namespace StockExchange
{
    /// <summary>
    /// 星际金融终端（UiDualNavWindow 1102×787）：合并替代旧版互斥的 MarketWindow 与 ChartWindow。
    /// 3 个一级分类 × 2 个二级子页 = 6 个完整视图：
    ///   - 星际行情：全星系行情（PagedList + 36期蜡烛 K 线联动）、套利机会排行
    ///   - 量化产线：已部署交易所（CardBrowser）、告警与限价单
    ///   - 账本与规则：本局盈亏账本（KPI + 占比条）、规则与设置（打开模组设置页）
    /// </summary>
    internal sealed class StockTerminalWindow : UiDualNavWindow
    {
        internal static StockTerminalWindow Current;

        private const int ChartPeriods = 36;
        private const int ChartGridLines = 4;
        private const int ArbRowCount = 12;
        private const int AlertRowCount = 14;

        private static readonly Color UpColor = new Color(0.92f, 0.35f, 0.32f, 1f);
        private static readonly Color DownColor = new Color(0.31f, 0.79f, 0.50f, 1f);
        private static readonly Color NowLineColor = new Color(0.92f, 0.63f, 0.24f, 0.80f);
        private static readonly Color GridLineColor = new Color(0.54f, 0.71f, 0.80f, 0.14f);
        private static readonly Color PlotBgColor = new Color(0.02f, 0.05f, 0.08f, 0.85f);

        private sealed class StarQuote
        {
            public StarData Star;
            public string Key;
            public string Name;
            public double DistanceLy;
            public double Price;
            public double ChangePct;
            public double ImpactPct;
            public int BuiltCount;
        }

        private sealed class ExchangeMachineEntry
        {
            public string Key;
            public PlanetFactory Factory;
            public StarData Star;
            public int FracId;
            public int EntityId;
            public int Mode;
            public int InputCount;
            public int OutputCount;
            public float Power;
            public bool LimitEnabled;
            public bool LimitSatisfied;
            public int LimitMilli;
            public int StackMode;
            public string AlertReason;
            public bool HasAlert;
        }

        // ===== 复用 K 线采样数组（S-M1） =====
        private readonly double[] _kOpen = new double[ChartPeriods];
        private readonly double[] _kClose = new double[ChartPeriods];
        private readonly double[] _kHigh = new double[ChartPeriods];
        private readonly double[] _kLow = new double[ChartPeriods];

        // ===== 市场缓存 =====
        private readonly List<StarQuote> _allQuotes = new List<StarQuote>();
        private readonly List<StarQuote> _filteredQuotes = new List<StarQuote>();
        private readonly Dictionary<int, int> _builtCountByStar = new Dictionary<int, int>();
        private readonly List<ExchangeMachineEntry> _machines = new List<ExchangeMachineEntry>();
        private readonly List<ExchangeMachineEntry> _alerts = new List<ExchangeMachineEntry>();

        private StarData _selectedStar;
        private string _searchQuery = string.Empty;
        private int _lastGalaxySeed = int.MinValue;
        private long _lastEpoch = long.MinValue;
        private int _lastImpactRev = -1;
        private int _lastLang = int.MinValue;
        private bool _marketDirty = true;
        private float _nextScanTime;

        // ===== 页面 1：全星系行情 =====
        private Text _kpiLocalVal;
        private Text _kpiLocalTitle;
        private Text _kpiArbVal;
        private Text _kpiMinMaxVal;
        private Text _kpiEpochVal;
        private UiProgressBar _kpiEpochBar;
        private UiInputField _searchInput;
        private UiComboBox _sortCombo;
        private UiCheckBox _onlyDeployedCheck;
        private Text _starCountLabel;
        private UiPagedList<StarQuote> _starList;

        private Text _chartStarName;
        private Text _chartStarMeta;
        private Text _chartQuotesText;
        private Text _chartOhlcText;
        private Text _chartRangeVal;
        private Text _chartImpactVal;
        private Text _chartAdviceVal;
        private UiFlatButton _navBtn;
        private UiFlatButton _pinBtn;
        private readonly Text[] _chartTicks = new Text[ChartGridLines];
        private readonly RectTransform[] _wicks = new RectTransform[ChartPeriods];
        private readonly Image[] _wickImages = new Image[ChartPeriods];
        private readonly RectTransform[] _bodies = new RectTransform[ChartPeriods];
        private readonly Image[] _bodyImages = new Image[ChartPeriods];
        private RectTransform _nowLine;
        private float _plotX;
        private float _plotY;
        private float _plotW;
        private float _plotH;

        // ===== 页面 2：套利机会排行 =====
        private readonly Text[] _arbTexts = new Text[ArbRowCount];
        private readonly StarData[] _arbBuyStars = new StarData[ArbRowCount];
        private readonly StarData[] _arbSellStars = new StarData[ArbRowCount];
        private readonly UiFlatButton[] _arbBuyBtns = new UiFlatButton[ArbRowCount];
        private readonly UiFlatButton[] _arbSellBtns = new UiFlatButton[ArbRowCount];

        // ===== 页面 3：已部署交易所 =====
        private UiCardBrowser<ExchangeMachineEntry> _machineBrowser;
        private ExchangeMachineEntry _selectedMachine;
        private UiFlatButton _machineNavBtn;

        // ===== 页面 4：告警与限价单 =====
        private Text _alertSummary;
        private readonly Text[] _alertTexts = new Text[AlertRowCount];
        private readonly StarData[] _alertStars = new StarData[AlertRowCount];
        private readonly UiFlatButton[] _alertNavBtns = new UiFlatButton[AlertRowCount];

        // ===== 页面 5：本局盈亏账本 =====
        private Text _ledNetVal;
        private Text _ledBuyVal;
        private Text _ledSellVal;
        private Text _ledPhotonVal;
        private Text _ledTaxVal;
        private Text _ledDiscountVal;
        private UiProgressBar _ledBuyBar;
        private UiProgressBar _ledSellBar;
        private UiProgressBar _ledTaxBar;

        // ===== 页面 6：规则与设置 =====
        private Text _rulesBody;

        internal static StockTerminalWindow EnsureCreated()
        {
            if (Current != null && !Current.destroyed) return Current;
            if (!UiRuntime.CanCreateWindows()) return null;
            var win = Plugin.Mod.CreateWindow<StockTerminalWindow>(
                "stockexchange-terminal",
                L10N.T("光子证券交易所 · 星际金融终端", "Photon Stock Exchange · Terminal"));
            if (win == null) return null;
            Current = win;
            return win;
        }

        internal static void CloseAndInvalidate()
        {
            if (Current != null && !Current.destroyed)
            {
                Current._selectedStar = null;
                Current._marketDirty = true;
                Current._lastGalaxySeed = int.MinValue;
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

        internal void FocusStar(StarData star)
        {
            if (star == null) return;
            _selectedStar = star;
            JumpToPage(L10N.T("星际行情", "Market"), L10N.T("全星系行情", "All Systems"));
            RefreshMarketData(force: true);
            _starList?.Select("star-" + star.index);
            RedrawChart();
        }

        protected override IReadOnlyList<UiDualNavCategory> GetCategories()
        {
            string catMarket = L10N.T("星际行情", "Market");
            string catFleet = L10N.T("量化产线", "Fleet");
            string catLedger = L10N.T("账本与规则", "Ledger & Rules");

            return new[]
            {
                new UiDualNavCategory(catMarket, new[]
                {
                    new UiDualNavPage(catMarket, L10N.T("全星系行情", "All Systems"), BuildMarketPage, UpdateMarketPage),
                    new UiDualNavPage(catMarket, L10N.T("套利机会排行", "Arbitrage"), BuildArbitragePage, UpdateArbitragePage),
                }),
                new UiDualNavCategory(catFleet, new[]
                {
                    new UiDualNavPage(catFleet, L10N.T("已部署交易所", "Deployed"), BuildFleetPage, UpdateFleetPage),
                    new UiDualNavPage(catFleet, L10N.T("告警与限价单", "Alerts & Limits"), BuildAlertsPage, UpdateAlertsPage),
                }),
                new UiDualNavCategory(catLedger, new[]
                {
                    new UiDualNavPage(catLedger, L10N.T("本局盈亏账本", "Profit Ledger"), BuildLedgerPage, UpdateLedgerPage),
                    new UiDualNavPage(catLedger, L10N.T("规则与设置", "Rules & Settings"), BuildRulesPage, UpdateRulesPage),
                }),
            };
        }

        protected override void _OnCreate()
        {
            base._OnCreate();
            HideHeaderTitle();
            StockUi.StripBloom(this);
        }

        protected override void _OnOpen()
        {
            base._OnOpen();
            HideHeaderTitle();
            StockUi.StripBloom(this);
            _marketDirty = true;
            RefreshMarketData(force: true);
            RefreshMachines();
        }

        /// <summary>隐藏标题栏文字，避免与顶部「星际行情」等导航页签重叠。</summary>
        private void HideHeaderTitle()
        {
            Transform title = transform.Find("panel-bg/title-text");
            if (title != null)
            {
                title.gameObject.SetActive(false);
            }
            Text[] texts = GetComponentsInChildren<Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                Text txt = texts[i];
                if (txt != null && txt.gameObject.name == "title-text" && txt.gameObject.activeSelf)
                {
                    txt.gameObject.SetActive(false);
                }
            }
        }

        protected override void _OnUpdate()
        {
            base._OnUpdate();
            if (Time.unscaledTime >= _nextScanTime)
            {
                _nextScanTime = Time.unscaledTime + 1.0f;
                RefreshMarketData(force: false);
                RefreshMachines();
            }
        }

        // ==================== 数据采集 ====================
        private void RefreshMarketData(bool force)
        {
            var galaxy = GameMain.galaxy;
            if (galaxy == null || galaxy.stars == null) return;
            long epoch = PriceService.GetEpoch();
            int impactRev = ExchangeState.ImpactRevision;
            int lang = UiRuntime.CurrentLanguageRevision;

            if (!force && !_marketDirty &&
                _lastGalaxySeed == galaxy.seed &&
                _lastEpoch == epoch &&
                _lastImpactRev == impactRev &&
                _lastLang == lang)
            {
                return;
            }
            _marketDirty = false;
            _lastGalaxySeed = galaxy.seed;
            _lastEpoch = epoch;
            _lastImpactRev = impactRev;
            _lastLang = lang;

            ScanDeployedCounts();

            _allQuotes.Clear();
            StarData local = GameMain.localStar;
            for (int i = 0; i < galaxy.starCount; i++)
            {
                StarData s = galaxy.stars[i];
                if (s == null) continue;
                double price = PriceService.GetPriceAt(s, epoch);
                double prev = PriceService.GetPriceAt(s, epoch - 1);
                double chg = prev > 1e-5 ? (price - prev) / prev * 100.0 : 0.0;
                double impact = ExchangeState.GetImpactOffset(s.index, epoch) * 100.0;
                _builtCountByStar.TryGetValue(s.index, out int built);
                _allQuotes.Add(new StarQuote
                {
                    Star = s,
                    Key = "star-" + s.index,
                    Name = UiRuntime.StarDisplayName(s, 14),
                    DistanceLy = UiRuntime.DistanceLy(local, s),
                    Price = price,
                    ChangePct = chg,
                    ImpactPct = impact,
                    BuiltCount = built,
                });
            }

            if (_selectedStar == null || _selectedStar.index < 0 || _selectedStar.index >= galaxy.starCount)
            {
                _selectedStar = local ?? (_allQuotes.Count > 0 ? _allQuotes[0].Star : null);
            }

            ApplyMarketFilter();
        }

        private void ApplyMarketFilter()
        {
            _filteredQuotes.Clear();
            string q = (_searchQuery ?? string.Empty).Trim();
            bool onlyBuilt = ExchangeState.PrefOnlyDeployed;
            for (int i = 0; i < _allQuotes.Count; i++)
            {
                var item = _allQuotes[i];
                if (onlyBuilt && item.BuiltCount <= 0) continue;
                if (q.Length > 0 && item.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                _filteredQuotes.Add(item);
            }

            int sort = ExchangeState.PrefSortMode;
            _filteredQuotes.Sort((a, b) =>
            {
                if (sort == 1) return b.Price.CompareTo(a.Price);
                if (sort == 2) return a.DistanceLy.CompareTo(b.DistanceLy);
                return a.Price.CompareTo(b.Price);
            });

            if (_starList != null)
            {
                _starList.Refresh(_filteredQuotes);
            }
            UiRuntime.SetText(_starCountLabel, string.Format(
                L10N.T("共 {0} / {1} 个星系", "{0} / {1} systems"),
                _filteredQuotes.Count, _allQuotes.Count));
            StockUi.StripBloom(this);
        }

        private void ScanDeployedCounts()
        {
            _builtCountByStar.Clear();
            var data = GameMain.data;
            if (data == null || data.factories == null) return;
            int exId = Plugin.RuntimeExchangeId;
            for (int i = 0; i < data.factoryCount && i < data.factories.Length; i++)
            {
                var pf = data.factories[i];
                var fs = pf?.factorySystem;
                if (fs == null || pf.planet?.star == null || fs.fractionatorPool == null || pf.entityPool == null) continue;
                int starIdx = pf.planet.star.index;
                int cursor = Math.Min(fs.fractionatorCursor, fs.fractionatorPool.Length);
                int cnt = 0;
                for (int f = 1; f < cursor; f++)
                {
                    ref var frac = ref fs.fractionatorPool[f];
                    if (frac.id != f || frac.entityId <= 0 || frac.entityId >= pf.entityPool.Length) continue;
                    if (pf.entityPool[frac.entityId].protoId == exId) cnt++;
                }
                if (cnt > 0)
                {
                    _builtCountByStar.TryGetValue(starIdx, out int cur);
                    _builtCountByStar[starIdx] = cur + cnt;
                }
            }
        }

        private void RefreshMachines()
        {
            _machines.Clear();
            _alerts.Clear();
            var data = GameMain.data;
            if (data == null || data.factories == null)
            {
                StockUi.StripBloom(this);
                return;
            }
            int exId = Plugin.RuntimeExchangeId;
            long epoch = PriceService.GetEpoch();
            double tax = Math.Max(0.0, Math.Min(0.5, Plugin.TaxRate.Value));

            for (int i = 0; i < data.factoryCount && i < data.factories.Length; i++)
            {
                var pf = data.factories[i];
                var fs = pf?.factorySystem;
                if (fs == null || pf.planet?.star == null || fs.fractionatorPool == null || pf.entityPool == null) continue;
                var star = pf.planet.star;
                double price = PriceService.GetPriceAt(star, epoch);
                int cursor = Math.Min(fs.fractionatorCursor, fs.fractionatorPool.Length);
                for (int f = 1; f < cursor; f++)
                {
                    ref var frac = ref fs.fractionatorPool[f];
                    if (frac.id != f || frac.entityId <= 0 || frac.entityId >= pf.entityPool.Length) continue;
                    if (pf.entityPool[frac.entityId].protoId != exId) continue;

                    int mode = ExchangeLogic.GetMode(in frac);
                    float power = ExchangeLogic.GetPowerRatio(fs, in frac);
                    var comp = ExchangeLogic.GetOrNullComponent(pf, frac.entityId);
                    bool limitOn = comp != null && comp.LimitEnabled;
                    int limitMilli = comp != null ? comp.LimitPriceMilli : ExchangeComponent.DefaultLimitPriceMilli;
                    bool limitOk = ExchangeLogic.IsLimitSatisfied(comp, mode, price, tax);
                    int stackMode = comp != null ? comp.OutputStackMode : 0;

                    string alert = null;
                    if (Plugin.RequirePower.Value && power <= 0.1f) alert = L10N.T("未供电", "No power");
                    else if (frac.productOutputCount >= ExchangeLogic.MaxOutputBuffer) alert = L10N.T("出口堵带", "Output full");
                    else if (!limitOk) alert = L10N.T("限价等待", "Limit waiting");
                    else if (frac.fluidInputCount <= 0) alert = L10N.T("缺料待机", "Starving");

                    var entry = new ExchangeMachineEntry
                    {
                        Key = $"{pf.planetId}:{frac.entityId}",
                        Factory = pf,
                        Star = star,
                        FracId = f,
                        EntityId = frac.entityId,
                        Mode = mode,
                        InputCount = frac.fluidInputCount,
                        OutputCount = frac.productOutputCount,
                        Power = power,
                        LimitEnabled = limitOn,
                        LimitSatisfied = limitOk,
                        LimitMilli = limitMilli,
                        StackMode = stackMode,
                        AlertReason = alert ?? L10N.T("正常", "OK"),
                        HasAlert = alert != null,
                    };
                    _machines.Add(entry);
                    if (entry.HasAlert) _alerts.Add(entry);
                }
            }
            StockUi.StripBloom(this);
        }

        // ==================== Page 1: 全星系行情 ====================
        private void BuildMarketPage(UiWindow win, RectTransform page)
        {
            float w = page.rect.width > 100f ? page.rect.width : 920f;
            float h = page.rect.height > 100f ? page.rect.height : 690f;
            float y = 6f;

            // 4 KPI Cards
            float kpiGap = 10f;
            float kpiW = (w - kpiGap * 3f) / 4f;
            _kpiLocalTitle = AddKpiCard(page, 0f, y, kpiW, 56f, "term-kpi-local", out _kpiLocalVal, StockTone.Gold);
            AddKpiCard(page, kpiW + kpiGap, y, kpiW, 56f, "term-kpi-arb", out _kpiArbVal, StockTone.Positive,
                L10N.T("最大跨星净套利", "Best Net Arbitrage"));
            AddKpiCard(page, (kpiW + kpiGap) * 2f, y, kpiW, 56f, "term-kpi-minmax", out _kpiMinMaxVal, StockTone.Accent,
                L10N.T("最低买 / 最高卖", "Lowest / Highest"));
            var kpi4 = StockUi.CreateContentCard(page, (kpiW + kpiGap) * 3f, y, kpiW, 56f, "term-kpi-epoch", false);
            kpi4.WithLayoutId("term-kpi-epoch");
            StockUi.AddText(kpi4, 10f, 6f, kpiW - 20f, 16f, L10N.T("周期倒计时", "Epoch Countdown"), 11,
                StockPalette.Muted, TextAnchor.MiddleLeft, "term-kpi-epoch-t");
            _kpiEpochVal = StockUi.AddText(kpi4, 10f, 22f, kpiW - 20f, 18f, string.Empty, 14,
                StockPalette.Accent, TextAnchor.MiddleLeft, "term-kpi-epoch-v");
            _kpiEpochBar = Ui.ProgressBar(kpi4, 10f, 44f, kpiW - 20f, 6f, null, StockPalette.NavAccent, "term-kpi-epoch-bar");
            y += 66f;

            // Toolbar
            _searchInput = Ui.InputField(page, 0f, y, 210f, placeholder: L10N.T("搜索星系名...", "Search system..."));
            _searchInput.Root.WithLayoutId("term-search");
            _searchInput.OnEndEdit += txt =>
            {
                _searchQuery = txt ?? string.Empty;
                ApplyMarketFilter();
            };

            _sortCombo = Ui.ComboBox(page, 220f, y, fontSize: 12, corner: true);
            _sortCombo.WithItems(L10N.IsChinese
                    ? new[] { "价格：低 → 高（买币）", "价格：高 → 低（卖币）", "距离：由近到远" }
                    : new[] { "Price: Low → High", "Price: High → Low", "Distance: Nearest" })
                .WithIndex(ExchangeState.PrefSortMode)
                .WithSize(195f, 26f);
            _sortCombo.OnSelChanged += idx =>
            {
                ExchangeState.PrefSortMode = idx;
                ExchangeState.SaveGlobalPrefs();
                ApplyMarketFilter();
            };
            StockUi.NormalizeTopLeft(_sortCombo, 220f, y);

            _onlyDeployedCheck = Ui.CheckBox(page, 428f, y + 3f, ExchangeState.PrefOnlyDeployed,
                L10N.T("仅看已部署", "Deployed only"), 12);
            _onlyDeployedCheck.WithSmallerBox(16f);
            _onlyDeployedCheck.OnChecked += val =>
            {
                ExchangeState.PrefOnlyDeployed = val;
                ExchangeState.SaveGlobalPrefs();
                ApplyMarketFilter();
            };

            _starCountLabel = StockUi.AddText(page, w - 180f, y, 180f, 26f, string.Empty, 12,
                StockPalette.Muted, TextAnchor.MiddleRight, "term-star-count");
            y += 36f;

            // Main-detail split: Left PagedList (310px) + Right K-line panel
            float bodyH = Math.Max(340f, h - y - 6f);
            float listW = 310f;
            _starList = Ui.PagedList<StarQuote>(page, 0f, y, listW, bodyH, q => q.Key, BindStarRow, o =>
            {
                o.ObjectName = "term-star-list";
                o.PageSize = 9;
                o.EmptyText = L10N.T("没有匹配的星系", "No matching systems");
            });
            _starList.WheelPaging = true;
            _starList.SelectionChanged += key =>
            {
                for (int i = 0; i < _filteredQuotes.Count; i++)
                {
                    if (_filteredQuotes[i].Key == key && _filteredQuotes[i].Star != null)
                    {
                        _selectedStar = _filteredQuotes[i].Star;
                        RedrawChart();
                        break;
                    }
                }
            };
            _starList.Root.WithLayoutId("term-star-list");

            // Right K-line card
            float detailX = listW + 12f;
            float detailW = Math.Max(320f, w - detailX);
            var card = StockUi.CreateContentCard(page, detailX, y, detailW, bodyH, "term-chart-card", showAccent: true);
            card.WithLayoutId("term-chart-card");

            _chartStarName = StockUi.AddText(card, 14f, 10f, detailW - 230f, 24f, string.Empty, 16,
                StockPalette.Title, TextAnchor.MiddleLeft, "term-chart-name");
            _chartStarMeta = StockUi.AddText(card, 14f, 34f, detailW - 230f, 18f, string.Empty, 12,
                StockPalette.Muted, TextAnchor.MiddleLeft, "term-chart-meta");
            _chartQuotesText = StockUi.AddText(card, 14f, 54f, detailW - 28f, 20f, string.Empty, 13,
                StockPalette.Gold, TextAnchor.MiddleLeft, "term-chart-quotes");

            _navBtn = Ui.FlatButton(card, detailW - 196f, 22f, L10N.T("星图导航线", "Navigate"),
                () => UiRuntime.ToggleNavigation(_selectedStar), 12, "term-nav-btn");
            if (_navBtn != null)
            {
                _navBtn.WithSize(102f, 26f);
                StockUi.NormalizeTopLeft(_navBtn, detailW - 198f, 12f);
            }
            _pinBtn = Ui.FlatButton(card, detailW - 84f, 22f, L10N.T("盯盘", "Pin"),
                () => UiRuntime.OpenMiniTickerForStar(_selectedStar), 12, "term-pin-btn");
            if (_pinBtn != null)
            {
                _pinBtn.WithSize(72f, 26f);
                StockUi.NormalizeTopLeft(_pinBtn, detailW - 86f, 12f);
            }

            StockUi.AddHorizontalDivider(card, 12f, 78f, detailW - 24f, StockPalette.CardHeaderSep, 1f, "term-chart-sep");
            StockUi.AddText(card, 14f, 84f, detailW - 200f, 18f,
                L10N.T("36 期历史蜡烛图（红涨绿跌 · 虚线为现价）", "36-period candlestick (red up, green down)"), 11,
                StockPalette.Muted, TextAnchor.MiddleLeft, "term-chart-hint");
            _chartOhlcText = StockUi.AddText(card, detailW - 190f, 84f, 176f, 18f, string.Empty, 11,
                StockPalette.Body, TextAnchor.MiddleRight, "term-chart-ohlc");

            // K-line plot
            _plotX = 52f;
            _plotY = 106f;
            _plotW = Math.Max(240f, detailW - _plotX - 16f);
            _plotH = Math.Max(180f, bodyH - 186f);
            var plotBg = StockUi.CreateFlatPanel(card, _plotX, _plotY, _plotW, _plotH, "term-kline-bg",
                PlotBgColor, showFrame: true, frameColor: StockPalette.CardBorder);
            plotBg.WithLayoutId("term-kline-bg");

            for (int g = 0; g < ChartGridLines; g++)
            {
                float gy = _plotY + _plotH * g / (ChartGridLines - 1f);
                StockUi.AddHorizontalDivider(card, _plotX, gy, _plotW, GridLineColor, 1f, "term-kgrid-" + g);
                _chartTicks[g] = StockUi.AddText(card, 6f, gy - 9f, 42f, 18f, string.Empty, 11,
                    StockPalette.Muted, TextAnchor.MiddleRight, "term-ktick-" + g);
            }
            for (int i = 0; i < ChartPeriods; i++)
            {
                var wick = StockUi.CreateFlatPanel(card, 0f, 0f, 1.5f, 1f, "term-wick-" + i, Color.clear, false, null);
                _wicks[i] = wick;
                _wickImages[i] = wick.GetComponent<Image>();
                var body = StockUi.CreateFlatPanel(card, 0f, 0f, 2f, 2f, "term-body-" + i, Color.clear, false, null);
                _bodies[i] = body;
                _bodyImages[i] = body.GetComponent<Image>();
            }
            _nowLine = StockUi.CreateFlatPanel(card, _plotX, _plotY, _plotW, 1.5f, "term-now-line", NowLineColor, false, null);

            // Bottom 3 mini cards
            float infoY = bodyH - 64f;
            float infoGap = 8f;
            float infoW = (detailW - 24f - infoGap * 2f) / 3f;
            AddKpiCard(card, 12f, infoY, infoW, 52f, "term-info-range", out _chartRangeVal, StockTone.Body,
                L10N.T("36 期波动区间", "36-Bar Range"));
            AddKpiCard(card, 12f + infoW + infoGap, infoY, infoW, 52f, "term-info-impact", out _chartImpactVal, StockTone.Accent,
                L10N.T("供需滑点偏移", "Market Impact"));
            AddKpiCard(card, 12f + (infoW + infoGap) * 2f, infoY, infoW, 52f, "term-info-advice", out _chartAdviceVal, StockTone.Positive,
                L10N.T("套利建议", "Advice"));

            RefreshMarketData(force: true);
            RedrawChart();
            StockUi.StripBloom(this);
        }

        private void BindStarRow(int index, StarQuote q, UiPagedSlot slot)
        {
            if (slot == null || q == null) return;
            slot.Title.text = q.Name;
            slot.Subtitle.text = q.BuiltCount > 0
                ? string.Format(L10N.T("{0:0.0} ly · 已建 {1} 台", "{0:0.0} ly · {1} built"), q.DistanceLy, q.BuiltCount)
                : string.Format(L10N.T("{0:0.0} ly · 未部署", "{0:0.0} ly · None"), q.DistanceLy);
            slot.Status.text = $"{q.Price:0.00} ({q.ChangePct:+0.0;-0.0;0.0}%)";
            slot.Status.color = StockPalette.Resolve(q.ChangePct >= 0 ? StockTone.Warning : StockTone.Positive);
        }

        private void UpdateMarketPage()
        {
            long epoch = PriceService.GetEpoch();
            double countdown = PriceService.GetSecondsUntilNextEpoch();
            double periodSec = Math.Max(60.0, Plugin.PricePeriodMinutes.Value * 60.0);
            UiRuntime.SetText(_kpiEpochVal, $"#{epoch} · {UiRuntime.FormatCountdown(countdown)}");
            if (_kpiEpochBar != null) _kpiEpochBar.Progress = Mathf.Clamp01(1f - (float)(countdown / periodSec));

            StarData local = GameMain.localStar;
            if (local != null)
            {
                double lp = PriceService.GetPriceAt(local, epoch);
                double prev = PriceService.GetPriceAt(local, epoch - 1);
                double chg = prev > 1e-5 ? (lp - prev) / prev * 100.0 : 0.0;
                UiRuntime.SetText(_kpiLocalTitle, L10N.T("本星 · ", "Local · ") + UiRuntime.StarDisplayName(local, 10));
                UiRuntime.SetText(_kpiLocalVal, $"{lp:0.00} ({chg:+0.0;-0.0;0.0}%)");
            }

            if (_allQuotes.Count > 0)
            {
                StarQuote cheapest = _allQuotes[0];
                StarQuote dearest = _allQuotes[0];
                for (int i = 1; i < _allQuotes.Count; i++)
                {
                    if (_allQuotes[i].Price < cheapest.Price) cheapest = _allQuotes[i];
                    if (_allQuotes[i].Price > dearest.Price) dearest = _allQuotes[i];
                }
                double tax = Math.Max(0.0, Math.Min(0.5, Plugin.TaxRate.Value));
                double buyCost = cheapest.Price * (1.0 + tax);
                double sellYield = dearest.Price * (1.0 - tax);
                double netPct = buyCost > 1e-5 ? (sellYield - buyCost) / buyCost * 100.0 : 0.0;
                UiRuntime.SetText(_kpiArbVal, $"{netPct:+0.0;-0.0;0.0}%");
                UiRuntime.SetText(_kpiMinMaxVal, $"{cheapest.Price:0.00} / {dearest.Price:0.00}");
            }
            RedrawChart();
        }

        private void RedrawChart()
        {
            if (_selectedStar == null || _chartStarName == null) return;
            long epoch = PriceService.GetEpoch();
            double priceNow = PriceService.GetPriceAt(_selectedStar, epoch);
            PriceService.GetQuotes(priceNow, out double buyCost, out double sellYield);
            double dist = UiRuntime.DistanceLy(GameMain.localStar, _selectedStar);
            _builtCountByStar.TryGetValue(_selectedStar.index, out int built);
            int photonCost = PriceService.GetEffectivePhotonCost(_selectedStar, out int discPct);

            UiRuntime.SetText(_chartStarName, UiRuntime.StarDisplayName(_selectedStar, 18));
            UiRuntime.SetText(_chartStarMeta, string.Format(
                L10N.T("距本星 {0:0.0} ly · 已部署 {1} 台", "{0:0.0} ly away · {1} built"), dist, built));
            UiRuntime.SetText(_chartQuotesText, string.Format(
                L10N.T("买币税后 {0:0.000} 帆/币  |  卖币税后 {1:0.000} 帆/币  |  光子 {2} 币{3}",
                    "Buy {0:0.000}  |  Sell {1:0.000}  |  Photon {2}c{3}"),
                buyCost, sellYield, photonCost, discPct > 0 ? $" (-{discPct}%)" : string.Empty));

            double min = double.MaxValue;
            double max = double.MinValue;
            for (int i = 0; i < ChartPeriods; i++)
            {
                double baseE = epoch - (ChartPeriods - 1 - i);
                _kOpen[i] = PriceService.GetPriceAtContinuous(_selectedStar, baseE);
                _kClose[i] = PriceService.GetPriceAtContinuous(_selectedStar, baseE + 0.999);
                _kHigh[i] = Math.Max(_kOpen[i], _kClose[i]);
                _kLow[i] = Math.Min(_kOpen[i], _kClose[i]);
                for (int k = 1; k < 8; k++)
                {
                    double p = PriceService.GetPriceAtContinuous(_selectedStar, baseE + k / 8.0);
                    if (p > _kHigh[i]) _kHigh[i] = p;
                    if (p < _kLow[i]) _kLow[i] = p;
                }
                if (_kLow[i] < min) min = _kLow[i];
                if (_kHigh[i] > max) max = _kHigh[i];
            }

            UiRuntime.SetText(_chartOhlcText, string.Format(
                L10N.T("高 {0:0.00} · 低 {1:0.00} · 现 {2:0.00}", "H {0:0.00} · L {1:0.00} · Now {2:0.00}"), max, min, priceNow));
            UiRuntime.SetText(_chartRangeVal, $"{min:0.00} ~ {max:0.00}");

            double impactPct = ExchangeState.GetImpactOffset(_selectedStar.index, epoch) * 100.0;
            UiRuntime.SetText(_chartImpactVal, $"{impactPct:+0.0;-0.0;0.0}%");
            StockPalette.Apply(_chartImpactVal, impactPct > 0.1 ? StockTone.Gold : impactPct < -0.1 ? StockTone.Accent : StockTone.Muted);

            double avg = Plugin.BasePrice.Value;
            if (priceNow <= avg * 0.85)
            {
                UiRuntime.SetText(_chartAdviceVal, L10N.T("★ 推荐买入囤币", "★ Buy Coins"));
                StockPalette.Apply(_chartAdviceVal, StockTone.Positive);
            }
            else if (priceNow >= avg * 1.2)
            {
                UiRuntime.SetText(_chartAdviceVal, L10N.T("★ 推荐卖出变现", "★ Sell Coins"));
                StockPalette.Apply(_chartAdviceVal, StockTone.Gold);
            }
            else
            {
                UiRuntime.SetText(_chartAdviceVal, L10N.T("区间震荡 · 观望", "Hold / Range"));
                StockPalette.Apply(_chartAdviceVal, StockTone.Muted);
            }

            double pad = Math.Max(0.02, (max - min) * 0.08);
            min -= pad;
            max += pad;
            for (int g = 0; g < ChartGridLines; g++)
            {
                double v = max - (max - min) * g / (ChartGridLines - 1.0);
                UiRuntime.SetText(_chartTicks[g], v.ToString("0.00"));
            }

            double step = _plotW / ChartPeriods;
            float bodyW = Mathf.Max(3f, (float)step * 0.56f);
            for (int i = 0; i < ChartPeriods; i++)
            {
                float cx = _plotX + (float)(i * step + step * 0.5);
                bool up = _kClose[i] >= _kOpen[i];
                Color col = up ? UpColor : DownColor;
                float yH = PriceToY(_kHigh[i], min, max);
                float yL = PriceToY(_kLow[i], min, max);
                SetBar(_wicks[i], _wickImages[i], cx - 0.75f, yH, 1.5f, Math.Max(1f, yL - yH), col);

                float yO = PriceToY(_kOpen[i], min, max);
                float yC = PriceToY(_kClose[i], min, max);
                SetBar(_bodies[i], _bodyImages[i], cx - bodyW * 0.5f, Math.Min(yO, yC), bodyW, Math.Max(1.5f, Math.Abs(yC - yO)), col);
            }
            if (_nowLine != null)
            {
                float yNow = PriceToY(priceNow, min, max);
                StockUi.NormalizeTopLeft(_nowLine, _plotX, yNow);
                _nowLine.sizeDelta = new Vector2(_plotW, 1.5f);
            }
        }

        private float PriceToY(double price, double min, double max)
        {
            if (max - min < 1e-9) return _plotY + _plotH * 0.5f;
            return _plotY + _plotH * (float)(1.0 - (price - min) / (max - min));
        }

        private static void SetBar(RectTransform rt, Image img, float left, float top, float w, float h, Color c)
        {
            if (rt == null) return;
            StockUi.NormalizeTopLeft(rt, left, top);
            rt.sizeDelta = new Vector2(w, h);
            if (img != null) img.color = c;
        }

        // ==================== Page 2: 套利机会排行 ====================
        private void BuildArbitragePage(UiWindow win, RectTransform page)
        {
            float w = page.rect.width > 100f ? page.rect.width : 920f;
            StockUi.AddText(page, 0f, 8f, w, 24f,
                L10N.T("税后跨星系净利差排行（低价买入星系 → 高价卖出星系）", "Top After-Tax Interstellar Arbitrage Routes"), 15,
                StockPalette.Title, TextAnchor.MiddleLeft, "term-arb-hdr");

            float y = 40f;
            for (int i = 0; i < ArbRowCount; i++)
            {
                int slot = i;
                var row = StockUi.CreateContentCard(page, 0f, y, w, 40f, "term-arb-row-" + i, showAccent: i == 0);
                _arbTexts[i] = StockUi.AddText(row, 12f, 4f, w - 230f, 32f, string.Empty, 13,
                    StockPalette.Body, TextAnchor.MiddleLeft, "term-arb-txt-" + i);
                _arbBuyBtns[i] = Ui.FlatButton(row, w - 206f, 20f, L10N.T("导航买星", "Nav Buy"),
                    () => UiRuntime.ToggleNavigation(_arbBuyStars[slot]), 11, "term-arb-buy-" + i);
                _arbBuyBtns[i]?.WithSize(94f, 24f);
                if (_arbBuyBtns[i] != null) StockUi.NormalizeTopLeft(_arbBuyBtns[i], w - 208f, 8f);

                _arbSellBtns[i] = Ui.FlatButton(row, w - 104f, 20f, L10N.T("导航卖星", "Nav Sell"),
                    () => UiRuntime.ToggleNavigation(_arbSellStars[slot]), 11, "term-arb-sell-" + i);
                _arbSellBtns[i]?.WithSize(94f, 24f);
                if (_arbSellBtns[i] != null) StockUi.NormalizeTopLeft(_arbSellBtns[i], w - 106f, 8f);
                y += 46f;
            }
            UpdateArbitragePage();
            StockUi.StripBloom(this);
        }

        private void UpdateArbitragePage()
        {
            if (_arbTexts[0] == null || _allQuotes.Count < 2) return;
            var asc = new List<StarQuote>(_allQuotes);
            asc.Sort((a, b) => a.Price.CompareTo(b.Price));
            double tax = Math.Max(0.0, Math.Min(0.5, Plugin.TaxRate.Value));
            int n = Math.Min(ArbRowCount, asc.Count / 2);
            for (int i = 0; i < ArbRowCount; i++)
            {
                bool ok = i < n;
                if (ok)
                {
                    var buy = asc[i];
                    var sell = asc[asc.Count - 1 - i];
                    double cost = buy.Price * (1.0 + tax);
                    double yield = sell.Price * (1.0 - tax);
                    double netPct = cost > 1e-5 ? (yield - cost) / cost * 100.0 : 0.0;
                    double dist = UiRuntime.DistanceLy(buy.Star, sell.Star);
                    _arbBuyStars[i] = buy.Star;
                    _arbSellStars[i] = sell.Star;
                    UiRuntime.SetText(_arbTexts[i], string.Format(
                        L10N.T("#{0}  {1} ({2:0.00})  →  {3} ({4:0.00})   |   净利 {5:+0.0;-0.0;0.0}%   ·   航距 {6:0.0} ly",
                            "#{0}  {1} ({2:0.00})  →  {3} ({4:0.00})   |   Net {5:+0.0;-0.0;0.0}%   ·   {6:0.0} ly"),
                        i + 1, buy.Name, cost, sell.Name, yield, netPct, dist));
                    StockPalette.Apply(_arbTexts[i], netPct > 0 ? StockTone.Positive : StockTone.Muted);
                }
                else
                {
                    UiRuntime.SetText(_arbTexts[i], string.Empty);
                }
                if (_arbBuyBtns[i] != null) _arbBuyBtns[i].gameObject.SetActive(ok);
                if (_arbSellBtns[i] != null) _arbSellBtns[i].gameObject.SetActive(ok);
            }
        }

        // ==================== Page 3: 已部署交易所 ====================
        private void BuildFleetPage(UiWindow win, RectTransform page)
        {
            float w = page.rect.width > 100f ? page.rect.width : 920f;
            float h = page.rect.height > 100f ? page.rect.height : 690f;
            _machineBrowser = Ui.CardBrowser<ExchangeMachineEntry>(page, 0f, 4f, w, h - 8f,
                m => m.Key,
                (_, m, slot) =>
                {
                    slot.Title.text = $"#{m.FracId} {UiRuntime.StarDisplayName(m.Star, 10)} · {ShortMode(m.Mode)}";
                    slot.Subtitle.text = $"{m.InputCount} / {m.OutputCount} · {m.Power * 100f:0}%";
                    slot.Status.text = m.AlertReason;
                    slot.Status.color = StockPalette.Resolve(m.HasAlert ? StockTone.Gold : StockTone.Positive);
                },
                (m, detail) =>
                {
                    _selectedMachine = m;
                    detail.SetTitle($"#{m.FracId} · {UiRuntime.StarDisplayName(m.Star, 14)} · {m.Factory?.planet?.displayName}");
                    string limitStr = m.LimitEnabled
                        ? string.Format(L10N.T("已启用（{0:0.000} 帆/币 · {1}）", "On ({0:0.000} · {1})"),
                            m.LimitMilli / 1000.0, m.LimitSatisfied ? L10N.T("达标", "Met") : L10N.T("等待", "Wait"))
                        : L10N.T("未启用", "Off");
                    detail.SetBody(string.Format(
                        L10N.T("模式：{0}\n状态：{1}\n供电比例：{2:0}%\n输入缓冲：{3} / 20000\n产出缓冲：{4} / 200\n限价单：{5}\n出口集装：{6}",
                            "Mode: {0}\nStatus: {1}\nPower: {2:0}%\nInput Buffer: {3} / 20000\nOutput Buffer: {4} / 200\nLimit Order: {5}\nStack Output: {6}"),
                        ExchangeLogic.ModeName(m.Mode), m.AlertReason, m.Power * 100f,
                        m.InputCount, m.OutputCount, limitStr,
                        m.StackMode == 0 ? L10N.T("自动（跟随科技）", "Auto") : m.StackMode + "x"));
                },
                o =>
                {
                    o.HeaderHeight = 36f;
                    o.FooterHeight = 36f;
                });
            if (_machineBrowser.Header != null)
            {
                StockUi.AddText(_machineBrowser.Header, 8f, 6f, w - 16f, 24f,
                    L10N.T("全星系已部署交易所实时巡检", "Galactic Deployed Exchanges"), 14,
                    StockPalette.Title, TextAnchor.MiddleLeft, "term-fleet-hdr");
            }
            if (_machineBrowser.Footer != null)
            {
                _machineNavBtn = Ui.FlatButton(_machineBrowser.Footer, w - 160f, 18f,
                    L10N.T("导航至此星系", "Navigate Star"),
                    () => UiRuntime.ToggleNavigation(_selectedMachine?.Star), 12, "term-fleet-nav");
                if (_machineNavBtn != null)
                {
                    _machineNavBtn.WithSize(148f, 24f);
                    StockUi.NormalizeTopLeft(_machineNavBtn, w - 158f, 6f);
                }
            }
            _machineBrowser.Refresh(_machines);
            StockUi.StripBloom(this);
        }

        private void UpdateFleetPage()
        {
            _machineBrowser?.Refresh(_machines);
        }

        // ==================== Page 4: 告警与限价单 ====================
        private void BuildAlertsPage(UiWindow win, RectTransform page)
        {
            float w = page.rect.width > 100f ? page.rect.width : 920f;
            _alertSummary = StockUi.AddText(page, 0f, 8f, w, 24f, string.Empty, 14,
                StockPalette.Title, TextAnchor.MiddleLeft, "term-alert-hdr");
            float y = 40f;
            for (int i = 0; i < AlertRowCount; i++)
            {
                int slot = i;
                var row = StockUi.CreateContentCard(page, 0f, y, w, 34f, "term-alert-row-" + i, false);
                _alertTexts[i] = StockUi.AddText(row, 12f, 2f, w - 140f, 30f, string.Empty, 12,
                    StockPalette.Gold, TextAnchor.MiddleLeft, "term-alert-txt-" + i);
                _alertNavBtns[i] = Ui.FlatButton(row, w - 110f, 17f, L10N.T("导航星系", "Navigate"),
                    () => UiRuntime.ToggleNavigation(_alertStars[slot]), 11, "term-alert-nav-" + i);
                _alertNavBtns[i]?.WithSize(96f, 22f);
                if (_alertNavBtns[i] != null) StockUi.NormalizeTopLeft(_alertNavBtns[i], w - 108f, 6f);
                y += 40f;
            }
            UpdateAlertsPage();
            StockUi.StripBloom(this);
        }

        private void UpdateAlertsPage()
        {
            if (_alertSummary == null) return;
            UiRuntime.SetText(_alertSummary, _alerts.Count > 0
                ? string.Format(L10N.T("当前共 {0} 台交易所存在告警或限价等待", "{0} exchanges need attention or waiting on limits"), _alerts.Count)
                : L10N.T("全星系交易所均运行正常，无异常节点", "All deployed exchanges are running smoothly."));
            for (int i = 0; i < AlertRowCount; i++)
            {
                bool ok = i < _alerts.Count;
                if (ok)
                {
                    var m = _alerts[i];
                    _alertStars[i] = m.Star;
                    UiRuntime.SetText(_alertTexts[i], $"#{m.FracId} · {UiRuntime.StarDisplayName(m.Star, 12)} · {ShortMode(m.Mode)} — [{m.AlertReason}]");
                }
                else
                {
                    UiRuntime.SetText(_alertTexts[i], string.Empty);
                }
                if (_alertNavBtns[i] != null) _alertNavBtns[i].gameObject.SetActive(ok);
            }
        }

        // ==================== Page 5: 本局盈亏账本 ====================
        private void BuildLedgerPage(UiWindow win, RectTransform page)
        {
            float w = page.rect.width > 100f ? page.rect.width : 920f;
            float gap = 12f;
            float cw = (w - gap * 3f) / 4f;

            AddKpiCard(page, 0f, 12f, cw, 78f, "term-led-net", out _ledNetVal, StockTone.Positive,
                L10N.T("累计净套利收益（帆）", "Net Arbitrage Profit (Sails)"));
            AddKpiCard(page, cw + gap, 12f, cw, 78f, "term-led-buy", out _ledBuyVal, StockTone.Accent,
                L10N.T("累计买入能量币", "Total Coins Bought"));
            AddKpiCard(page, (cw + gap) * 2f, 12f, cw, 78f, "term-led-sell", out _ledSellVal, StockTone.Gold,
                L10N.T("累计卖出/消费能量币", "Total Coins Sold / Spent"));
            AddKpiCard(page, (cw + gap) * 3f, 12f, cw, 78f, "term-led-photon", out _ledPhotonVal, StockTone.Title,
                L10N.T("累计兑换临界光子", "Total Photons Bought"));

            var card = StockUi.CreateContentCard(page, 0f, 108f, w, 178f, "term-led-bars", showAccent: true);
            StockUi.AddText(card, 16f, 12f, w - 32f, 22f,
                L10N.T("资金流量与印花税占比", "Cash Flow & Tax Share"), 14, StockPalette.Title, TextAnchor.MiddleLeft, "term-led-bt");

            StockUi.AddText(card, 16f, 44f, 180f, 20f, L10N.T("买入太阳帆支出", "Buy Sail Spend"), 12, StockPalette.Muted, TextAnchor.MiddleLeft, "term-lb1");
            _ledBuyBar = Ui.ProgressBar(card, 200f, 49f, w - 220f, 10f, null, StockPalette.NavAccent, "term-bar-buy");

            StockUi.AddText(card, 16f, 76f, 180f, 20f, L10N.T("卖出太阳帆回收", "Sell Sail Revenue"), 12, StockPalette.Muted, TextAnchor.MiddleLeft, "term-lb2");
            _ledSellBar = Ui.ProgressBar(card, 200f, 81f, w - 220f, 10f, null, DownColor, "term-bar-sell");

            StockUi.AddText(card, 16f, 108f, 180f, 20f, L10N.T("累计缴纳印花税", "Total Stamp Tax Paid"), 12, StockPalette.Muted, TextAnchor.MiddleLeft, "term-lb3");
            _ledTaxBar = Ui.ProgressBar(card, 200f, 113f, w - 220f, 10f, null, UpColor, "term-bar-tax");

            _ledTaxVal = StockUi.AddText(card, 16f, 142f, 400f, 22f, string.Empty, 13, StockPalette.Warning, TextAnchor.MiddleLeft, "term-led-tax");
            _ledDiscountVal = StockUi.AddText(card, 430f, 142f, w - 446f, 22f, string.Empty, 13, StockPalette.Positive, TextAnchor.MiddleRight, "term-led-disc");
            UpdateLedgerPage();
            StockUi.StripBloom(this);
        }

        private void UpdateLedgerPage()
        {
            if (_ledNetVal == null) return;
            var led = ExchangeState.GetLedger();
            long net = led.NetProfitSails;
            UiRuntime.SetText(_ledNetVal, (net >= 0 ? "+" : "") + UiRuntime.FormatCount(net));
            StockPalette.Apply(_ledNetVal, net >= 0 ? StockTone.Positive : StockTone.Warning);
            UiRuntime.SetText(_ledBuyVal, UiRuntime.FormatCount(led.CoinsBought));
            UiRuntime.SetText(_ledSellVal, UiRuntime.FormatCount(led.CoinsSold));
            UiRuntime.SetText(_ledPhotonVal, UiRuntime.FormatCount(led.PhotonsBought));
            UiRuntime.SetText(_ledTaxVal, string.Format(L10N.T("累计印花税：{0} 太阳帆", "Total Stamp Tax: {0} sails"), UiRuntime.FormatCount(led.TaxSails)));
            UiRuntime.SetText(_ledDiscountVal, string.Format(L10N.T("戴森球累计节省：{0} 能量币", "Dyson Discount Saved: {0} coins"), UiRuntime.FormatCount(led.DysonDiscountCoins)));

            double maxFlow = Math.Max(1.0, Math.Max(led.SailsSpentBuying, Math.Max(led.SailsEarnedSelling, led.TaxSails)));
            if (_ledBuyBar != null) _ledBuyBar.Progress = Mathf.Clamp01((float)(led.SailsSpentBuying / maxFlow));
            if (_ledSellBar != null) _ledSellBar.Progress = Mathf.Clamp01((float)(led.SailsEarnedSelling / maxFlow));
            if (_ledTaxBar != null) _ledTaxBar.Progress = Mathf.Clamp01((float)(led.TaxSails / maxFlow));
        }

        // ==================== Page 6: 规则与设置 ====================
        private void BuildRulesPage(UiWindow win, RectTransform page)
        {
            float w = page.rect.width > 100f ? page.rect.width : 920f;
            var card = StockUi.CreateContentCard(page, 0f, 12f, w, 260f, "term-rules-card", showAccent: true);
            StockUi.AddText(card, 16f, 12f, w - 220f, 24f,
                L10N.T("当前生效的经济与自动化规则", "Active Economy & Automation Rules"), 15,
                StockPalette.Title, TextAnchor.MiddleLeft, "term-rules-title");
            var openOpts = Ui.FlatButton(card, w - 184f, 24f, L10N.T("打开模组设置 ↗", "Open Settings ↗"),
                Options.OpenWindow, 12, "term-open-opts");
            if (openOpts != null)
            {
                openOpts.WithSize(168f, 26f);
                StockUi.NormalizeTopLeft(openOpts, w - 184f, 11f);
            }
            StockUi.AddHorizontalDivider(card, 14f, 44f, w - 28f, StockPalette.CardHeaderSep, 1f, "term-rules-sep");
            _rulesBody = StockUi.AddText(card, 16f, 54f, w - 32f, 196f, string.Empty, 13,
                StockPalette.Body, TextAnchor.UpperLeft, "term-rules-body");
            UpdateRulesPage();
            StockUi.StripBloom(this);
        }

        private void UpdateRulesPage()
        {
            if (_rulesBody == null) return;
            UiRuntime.SetText(_rulesBody, string.Format(
                L10N.T(
                    "全局基准价：{0:0.00} 帆/币\n印花税率：{1:0.0}%\n星系地区价差：±{2:0}%\n周期波动幅度：±{3:0}% / 每 {4} 分钟\n临界光子基础兑换价：{5} 能量币 = 1 光子\n星系供需滑点：{6}\n戴森球光子折扣：{7}\n解锁科技 ID：{8}\n\n提示：买卖方向均已启用对称千分位累计；所有统计已并入原版 P 键面板。",
                    "Global Base Price: {0:0.00} sails/coin\nStamp Tax Rate: {1:0.0}%\nRegional Spread: ±{2:0}%\nVolatility: ±{3:0}% per {4} min\nBase Photon Cost: {5} coins = 1 photon\nMarket Impact: {6}\nDyson Photon Discount: {7}\nUnlock Tech ID: {8}\n\nNote: Both buy and sell use symmetric milli-unit settlement; stats are integrated into the vanilla P panel."),
                Plugin.BasePrice.Value,
                Plugin.TaxRate.Value * 100.0,
                Plugin.RegionSpread.Value * 100.0,
                Plugin.Volatility.Value * 100.0,
                Plugin.PricePeriodMinutes.Value,
                Plugin.PhotonCoinCost.Value,
                Plugin.EnableMarketImpact.Value ? L10N.T("已启用（每期衰减 30%）", "Enabled (30% decay/epoch)") : L10N.T("已关闭", "Disabled"),
                Plugin.EnableDysonPhotonDiscount.Value ? L10N.T("已启用（最高减免 30%）", "Enabled (up to 30% off)") : L10N.T("已关闭", "Disabled"),
                Plugin.UnlockTechId.Value));
        }

        // ==================== Helpers ====================
        private static Text AddKpiCard(RectTransform parent, float left, float top, float width, float height,
            string id, out Text valueText, StockTone valueTone, string title = "")
        {
            var card = StockUi.CreateContentCard(parent, left, top, width, height, id, false);
            card.WithLayoutId(id);
            var titleText = StockUi.AddText(card, 10f, 6f, width - 20f, 16f, title, 11,
                StockPalette.Muted, TextAnchor.MiddleLeft, id + "-t");
            valueText = StockUi.AddText(card, 10f, 24f, width - 20f, height - 28f, string.Empty, 15,
                StockPalette.Resolve(valueTone), TextAnchor.MiddleLeft, id + "-v");
            return titleText;
        }

        private static string ShortMode(int mode)
        {
            if (mode == (int)TradeMode.SellSails) return L10N.T("卖币", "Sell");
            if (mode == (int)TradeMode.BuyPhotons) return L10N.T("换光子", "Photon");
            return L10N.T("买币", "Buy");
        }
    }
}
