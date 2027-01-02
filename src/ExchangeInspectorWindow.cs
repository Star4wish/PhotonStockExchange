using System;
using DSPCore;
using UnityEngine;
using UnityEngine.UI;

namespace StockExchange
{
    /// <summary>
    /// 建筑检查器（520×410）：DSPCore 0.3.0 原生 BindBuildingWindow 绑定。
    /// - 对称用 CanvasGroup 隐藏/恢复原版 UIFractionatorWindow，彻底解决同族建筑互切隐形缺陷（S-H1）；
    /// - 呈现「输入槽 → 税后汇率 & 千分位累计进度条 → 产出槽」工业心智模型；
    /// - 左键点击输入/产出 Ui.ItemSlot 按玩家背包实际剩余空间安全取回缓冲（绝不删物）；
    /// - 支持限价单开关/阈值、1–4 叠集装输出与蓝图 Shift+C/V 复制粘贴提示。
    /// </summary>
    internal sealed class ExchangeInspectorWindow : UiWindow
    {
        private const float WindowW = 520f;
        private const float WindowH = 410f;
        private const float Pad = 14f;
        private const float InnerW = WindowW - Pad * 2f; // 492

        private static readonly TradeMode[] ModeOrder = { TradeMode.SellSails, TradeMode.BuySails, TradeMode.BuyPhotons };
        private static readonly string[] StackLabelsCn = { "自动（跟随科技）", "固定 1 叠", "固定 2 叠", "固定 4 叠" };
        private static readonly string[] StackLabelsEn = { "Auto (Tech)", "Fixed 1x", "Fixed 2x", "Fixed 4x" };

        private static ExchangeInspectorWindow _current;

        // ===== 原版 UIFractionatorWindow CanvasGroup 对称隐藏 state =====
        private CanvasGroup _vanillaCg;
        private float _savedAlpha = 1f;
        private bool _savedRaycasts = true;
        private bool _savedInteractable = true;
        private bool _vanillaHidden;

        // ===== 当前绑定目标 =====
        private PlanetFactory _boundFactory;
        private int _boundEntityId;
        private int _boundFracId;

        // ===== UI 引用 =====
        private UiFlatButton _openTermBtn;
        private Text _headerLeftTitle;
        private Text _headerLeftSub;
        private Text _headerPowerText;
        private Text _headerPowerSub;

        private readonly UiFlatButton[] _modeButtons = new UiFlatButton[3];
        private readonly Image[] _modeAccents = new Image[3];

        private Text _coreTitle;
        private Text _throughputText;
        private UiIconSlot _inSlot;
        private UiProgressBar _inBar;
        private Text _inCountText;
        private UiIconSlot _outSlot;
        private UiProgressBar _outBar;
        private Text _outCountText;
        private Text _rateMainText;
        private Text _rateSubText;
        private UiProgressBar _progBar;
        private Text _progLabelText;
        private Text _symNoteText;
        private UiFlatButton _refundBothBtn;

        private Text _autoTitle;
        private Text _orderBadgeText;
        private Image _orderBadgeBg;
        private UiCheckBox _limitCheck;
        private Text _limitLabelText;
        private UiInputField _limitField;
        private Text _limitUnitText;
        private Text _stackLabel;
        private UiComboBox _stackCombo;
        private UiFlatButton _copyBtn;
        private UiFlatButton _pasteBtn;
        private Text _footerLeft;
        private Text _footerRight;

        private static int[] _clipboardBlueprint;
        private bool _suppressUiEvents;
        private bool _hasSnapshot;
        private long _lastSignature = long.MinValue;
        private int _lastModeInputId = -1;
        private int _lastModeOutputId = -1;
        private bool _placedOnce;

        internal static void BindBuilding(ExchangeInspectorWindow window, PlanetFactory factory, int entityId)
        {
            if (window == null) return;
            _current = window;
            window.AttachTarget(factory, entityId);
        }

        internal static void ResetSnapshot()
        {
            if (_current != null && !_current.destroyed)
            {
                _current._hasSnapshot = false;
                _current._boundFactory = null;
                _current._boundEntityId = 0;
                _current._boundFracId = 0;
                _current.RestoreVanillaWindow();
            }
        }

        internal static void DestroyStatic()
        {
            if (_current != null && !_current.destroyed)
            {
                _current.RestoreVanillaWindow();
            }
            _current = null;
        }

        private void AttachTarget(PlanetFactory factory, int entityId)
        {
            _boundFactory = factory;
            _boundEntityId = entityId;
            _boundFracId = 0;
            if (factory != null && factory.entityPool != null && entityId > 0 && entityId < factory.entityPool.Length)
            {
                _boundFracId = factory.entityPool[entityId].fractionatorId;
            }
            _hasSnapshot = false;
            HideVanillaWindow();
            if (!_placedOnce)
            {
                PlaceInitial();
            }
            Refresh(force: true);
        }

        private void HideVanillaWindow()
        {
            try
            {
                var ui = UIRoot.instance?.uiGame;
                var vanilla = ui != null ? ui.fractionatorWindow : null;
                if (vanilla == null) return;
                var cg = vanilla.GetComponent<CanvasGroup>();
                if (cg == null)
                {
                    cg = vanilla.gameObject.AddComponent<CanvasGroup>();
                }
                if (!_vanillaHidden || _vanillaCg != cg)
                {
                    _vanillaCg = cg;
                    _savedAlpha = cg.alpha;
                    _savedRaycasts = cg.blocksRaycasts;
                    _savedInteractable = cg.interactable;
                    _vanillaHidden = true;
                }
                cg.alpha = 0f;
                cg.blocksRaycasts = false;
                cg.interactable = false;
            }
            catch (Exception e)
            {
                Plugin.LogError("hide vanilla fractionator window failed", e);
            }
        }

        private void RestoreVanillaWindow()
        {
            if (!_vanillaHidden) return;
            _vanillaHidden = false;
            try
            {
                if (_vanillaCg != null)
                {
                    _vanillaCg.alpha = _savedAlpha;
                    _vanillaCg.blocksRaycasts = _savedRaycasts;
                    _vanillaCg.interactable = _savedInteractable;
                }
            }
            catch
            {
            }
            _vanillaCg = null;
        }

        private void PlaceInitial()
        {
            _placedOnce = true;
            try
            {
                RectTransform root = GetComponent<RectTransform>();
                RectTransform parent = root.parent as RectTransform;
                UiRuntime.GetParentSize(parent, out float pw, out float ph);
                float desiredLeft = (pw - WindowW) * 0.5f + 160f;
                float desiredTop = (ph - WindowH) * 0.5f;
                UiRuntime.ClampAndPlaceWindow(root, WindowW, WindowH, desiredLeft, desiredTop);
            }
            catch (Exception e)
            {
                Plugin.LogError("place exchange inspector failed", e);
            }
        }

        protected override void _OnCreate()
        {
            try
            {
                RectTransform root = GetComponent<RectTransform>();
                root.sizeDelta = new Vector2(WindowW, WindowH);
                OnFree += RestoreVanillaWindow;

                // 标题栏快捷入口
                _openTermBtn = Ui.FlatButton(root, WindowW - 146f, 19f,
                    L10N.T("星际金融终端 ↗", "Terminal ↗"),
                    UiRuntime.ToggleTerminalWindow, 12, "insp-open-terminal");
                if (_openTermBtn != null)
                {
                    _openTermBtn.WithSize(112f, 22f);
                    StockUi.NormalizeTopLeft(_openTermBtn, WindowW - 148f, 8f);
                    _openTermBtn.RectTrans.WithLayoutId("insp-open-terminal");
                }

                float y = 46f;

                // Row 0: 页头带 (50px)
                var header = StockUi.CreateFlatPanel(root, Pad, y, InnerW, 50f, "insp-header",
                    new Color(0.09f, 0.16f, 0.24f, 0.65f), showFrame: false, frameColor: null);
                header.WithLayoutId("insp-header");
                StockUi.AddHorizontalDivider(header, 0f, 49f, InnerW, StockPalette.HeaderBorder, 1f, "insp-header-line");
                _headerLeftTitle = StockUi.AddText(header, 10f, 6f, 320f, 20f, string.Empty, 14,
                    StockPalette.Title, TextAnchor.MiddleLeft, "insp-header-title");
                _headerLeftSub = StockUi.AddText(header, 10f, 27f, 320f, 18f, string.Empty, 12,
                    StockPalette.Muted, TextAnchor.MiddleLeft, "insp-header-sub");
                _headerPowerText = StockUi.AddText(header, 330f, 6f, 152f, 20f, string.Empty, 12,
                    StockPalette.Positive, TextAnchor.MiddleRight, "insp-power-text");
                _headerPowerSub = StockUi.AddText(header, 330f, 27f, 152f, 18f, string.Empty, 12,
                    StockPalette.Muted, TextAnchor.MiddleRight, "insp-power-sub");
                y += 58f;

                // Row 1: 3 等宽模式切换按钮 (42px)
                float btnGap = 8f;
                float btnW = (InnerW - btnGap * 2f) / 3f;
                string[] modeIds = { "insp-mode-sell", "insp-mode-buy", "insp-mode-photon" };
                for (int i = 0; i < 3; i++)
                {
                    TradeMode m = ModeOrder[i];
                    float bx = Pad + i * (btnW + btnGap);
                    UiFlatButton btn = Ui.FlatButton(root, bx, y + 21f, string.Empty, () => OnModeClicked(m), 13, modeIds[i]);
                    if (btn != null)
                    {
                        btn.WithSize(btnW, 42f);
                        StockUi.NormalizeTopLeft(btn, bx, y);
                        btn.RectTrans.WithLayoutId(modeIds[i]);
                        var accent = StockUi.CreateFlatPanel(btn.RectTrans, 0f, 0f, 3f, 42f, modeIds[i] + "-accent",
                            StockPalette.StrongAccent, showFrame: false, frameColor: null);
                        _modeAccents[i] = accent.GetComponent<Image>();
                        _modeButtons[i] = btn;
                    }
                }
                y += 50f;

                // Row 2: 核心流转卡 (146px)
                var coreCard = StockUi.CreateContentCard(root, Pad, y, InnerW, 146f, "insp-core-card", showAccent: true);
                coreCard.WithLayoutId("insp-core-card");
                _coreTitle = StockUi.AddText(coreCard, 12f, 6f, 330f, 20f, string.Empty, 12,
                    StockPalette.Title, TextAnchor.MiddleLeft, "insp-core-title");
                _throughputText = StockUi.AddText(coreCard, 340f, 6f, 140f, 20f, string.Empty, 12,
                    StockPalette.Accent, TextAnchor.MiddleRight, "insp-throughput");
                StockUi.AddHorizontalDivider(coreCard, 10f, 28f, InnerW - 20f, StockPalette.CardHeaderSep, 1f, "insp-core-sep");

                // 左：输入槽（点击取回缓冲）
                StockUi.AddText(coreCard, 12f, 32f, 92f, 16f, L10N.T("输入缓冲", "Input"), 12,
                    StockPalette.Muted, TextAnchor.MiddleCenter, "insp-in-lbl");
                _inSlot = Ui.ItemSlot(coreCard, 32f, 49f, null, count: 0, inc: 0, size: 52f);
                _inSlot.Root.WithLayoutId("insp-in-slot");
                _inSlot.OnClick += _ => OnRefundSlotClicked(true);
                _inBar = Ui.ProgressBar(coreCard, 14f, 104f, 88f, 6f, null, new Color(0.35f, 0.78f, 0.93f, 1f), "insp-in-bar");
                _inCountText = StockUi.AddText(coreCard, 10f, 111f, 96f, 16f, string.Empty, 11,
                    StockPalette.Body, TextAnchor.MiddleCenter, "insp-in-cnt");

                // 中：汇率 + 千分位累计进度
                _rateMainText = StockUi.AddText(coreCard, 112f, 36f, 268f, 24f, string.Empty, 16,
                    StockPalette.Gold, TextAnchor.MiddleCenter, "insp-rate-main");
                _rateSubText = StockUi.AddText(coreCard, 112f, 60f, 268f, 18f, string.Empty, 12,
                    StockPalette.Muted, TextAnchor.MiddleCenter, "insp-rate-sub");
                _progBar = Ui.ProgressBar(coreCard, 126f, 84f, 240f, 10f, null, StockPalette.StrongAccent, "insp-prog-bar");
                _progBar.RectTrans.WithLayoutId("insp-prog-bar");
                _progLabelText = StockUi.AddText(coreCard, 112f, 98f, 268f, 18f, string.Empty, 12,
                    StockPalette.Body, TextAnchor.MiddleCenter, "insp-prog-lbl");

                // 右：产出槽（点击取回缓冲）
                StockUi.AddText(coreCard, 388f, 32f, 92f, 16f, L10N.T("产出缓冲", "Output"), 12,
                    StockPalette.Muted, TextAnchor.MiddleCenter, "insp-out-lbl");
                _outSlot = Ui.ItemSlot(coreCard, 408f, 49f, null, count: 0, inc: 0, size: 52f);
                _outSlot.Root.WithLayoutId("insp-out-slot");
                _outSlot.OnClick += _ => OnRefundSlotClicked(false);
                _outBar = Ui.ProgressBar(coreCard, 390f, 104f, 88f, 6f, null, StockPalette.StrongAccent, "insp-out-bar");
                _outCountText = StockUi.AddText(coreCard, 386f, 111f, 96f, 16f, string.Empty, 11,
                    StockPalette.Body, TextAnchor.MiddleCenter, "insp-out-cnt");

                // 核心卡底行
                StockUi.AddHorizontalDivider(coreCard, 10f, 126f, InnerW - 20f, StockPalette.RowDivider, 1f, "insp-core-foot-sep");
                _symNoteText = StockUi.AddText(coreCard, 12f, 127f, 360f, 18f, string.Empty, 11,
                    StockPalette.Muted, TextAnchor.MiddleLeft, "insp-sym-note");
                _refundBothBtn = Ui.FlatButton(coreCard, 380f, 136f,
                    L10N.T("取回槽内缓冲", "Take Buffers"),
                    OnRefundBothClicked, 11, "insp-take-buf");
                if (_refundBothBtn != null)
                {
                    _refundBothBtn.WithSize(102f, 17f);
                    StockUi.NormalizeTopLeft(_refundBothBtn, 380f, 127.5f);
                    _refundBothBtn.WithTip(L10N.T("也可以直接左键点击上方输入/产出物品槽取回缓冲（背包满不删物）", "You can also left-click the input or output slot directly to retrieve buffers safely."));
                }
                y += 154f;

                // Row 3: 自动化控制卡 (76px)
                var autoCard = StockUi.CreateContentCard(root, Pad, y, InnerW, 76f, "insp-auto-card", showAccent: false);
                autoCard.WithLayoutId("insp-auto-card");
                _autoTitle = StockUi.AddText(autoCard, 12f, 5f, 220f, 20f,
                    L10N.T("自动化限价与集装", "Limit Order & Stacking"), 12,
                    StockPalette.Title, TextAnchor.MiddleLeft, "insp-auto-title");
                var badgeRt = StockUi.CreateFlatPanel(autoCard, 276f, 5f, 204f, 19f, "insp-order-badge",
                    new Color(0.07f, 0.20f, 0.15f, 0.85f), showFrame: true, frameColor: new Color(0.32f, 0.81f, 0.51f, 0.5f));
                _orderBadgeBg = badgeRt.GetComponent<Image>();
                _orderBadgeText = StockUi.AddText(badgeRt, 4f, 0f, 196f, 19f, string.Empty, 11,
                    StockPalette.Positive, TextAnchor.MiddleCenter, "insp-order-badge-txt");

                _limitCheck = Ui.CheckBox(autoCard, 12f, 28f, false, string.Empty, 12);
                _limitCheck.WithSmallerBox(16f);
                _limitCheck.OnChecked += OnLimitToggleChanged;
                _limitLabelText = StockUi.AddText(autoCard, 34f, 27f, 250f, 20f, string.Empty, 12,
                    StockPalette.Body, TextAnchor.MiddleLeft, "insp-limit-lbl");
                _limitField = Ui.NumberField(autoCard, 326f, 26f, 92f, value: 1.0, min: 0.05, max: 20.0, placeholder: "1.00");
                _limitField.Root.WithLayoutId("limit-val");
                _limitField.OnEndEdit += OnLimitValueCommitted;
                _limitUnitText = StockUi.AddText(autoCard, 422f, 27f, 62f, 20f,
                    L10N.T("帆/币", "sails/c"), 12, StockPalette.Muted, TextAnchor.MiddleLeft, "insp-limit-unit");

                _stackLabel = StockUi.AddText(autoCard, 12f, 51f, 70f, 20f,
                    L10N.T("出口集装：", "Stacking:"), 12, StockPalette.Muted, TextAnchor.MiddleLeft, "insp-stack-lbl");
                _stackCombo = Ui.ComboBox(autoCard, 82f, 50f, fontSize: 12, corner: true);
                _stackCombo.WithItems(L10N.IsChinese ? StackLabelsCn : StackLabelsEn)
                    .WithSize(150f, 22f);
                _stackCombo.OnSelChanged += OnStackChanged;
                StockUi.NormalizeTopLeft(_stackCombo, 82f, 50f);
                _stackCombo.GetComponent<RectTransform>()?.WithLayoutId("stack-combo");

                _copyBtn = Ui.FlatButton(autoCard, 298f, 61f,
                    L10N.T("复制配置", "Copy"),
                    OnCopyConfigClicked, 11, "insp-copy-cfg");
                if (_copyBtn != null)
                {
                    _copyBtn.WithSize(88f, 22f);
                    StockUi.NormalizeTopLeft(_copyBtn, 298f, 50f);
                    _copyBtn.WithTip(L10N.T("复制模式/限价/集装设置（同原生 Shift+C 蓝图复制）", "Copy mode/limit/stack settings (matches Shift+C blueprint copy)."));
                }
                _pasteBtn = Ui.FlatButton(autoCard, 392f, 61f,
                    L10N.T("粘贴配置", "Paste"),
                    OnPasteConfigClicked, 11, "insp-paste-cfg");
                if (_pasteBtn != null)
                {
                    _pasteBtn.WithSize(88f, 22f);
                    StockUi.NormalizeTopLeft(_pasteBtn, 392f, 50f);
                    _pasteBtn.WithTip(L10N.T("粘贴已复制配置到本机（同原生 Shift+V）", "Paste copied settings into this machine (matches Shift+V)."));
                }
                y += 82f;

                // Footer (22px)
                var footer = StockUi.CreateFooterCard(root, Pad, y, InnerW, 24f, "insp-footer");
                footer.WithLayoutId("insp-footer");
                _footerLeft = StockUi.AddText(footer, 10f, 2f, 340f, 20f,
                    L10N.T("切模式/点槽按实退包（背包满不删物）", "Safe refund on switch/slot click"), 11,
                    StockPalette.Muted, TextAnchor.MiddleLeft, "insp-foot-l");
                _footerRight = StockUi.AddText(footer, 340f, 2f, 142f, 20f,
                    L10N.T("统计已并入原版 P 面板", "Stats in vanilla P panel"), 11,
                    StockPalette.Accent, TextAnchor.MiddleRight, "insp-foot-r");
                StockUi.StripBloom(this);
            }
            catch (Exception e)
            {
                Plugin.LogError("create exchange inspector failed", e);
            }
        }

        protected override void _OnOpen()
        {
            HideVanillaWindow();
            Refresh(force: true);
            StockUi.StripBloom(this);
        }

        protected override void _OnUpdate()
        {
            try
            {
                if (!ExchangeLogic.TryGetExchange(_boundFactory?.factorySystem, _boundFracId, out _))
                {
                    RestoreVanillaWindow();
                    Close();
                    return;
                }
                Refresh(force: false);
            }
            catch (Exception e)
            {
                Plugin.LogError("exchange inspector update failed", e);
            }
        }

        protected override void _OnClose()
        {
            RestoreVanillaWindow();
            base._OnClose();
        }

        private void Refresh(bool force)
        {
            if (_headerLeftTitle == null || _boundFactory == null || _boundFactory.factorySystem == null)
            {
                return;
            }
            var fs = _boundFactory.factorySystem;
            if (!ExchangeLogic.TryGetExchange(fs, _boundFracId, out var frac))
            {
                return;
            }
            StarData star = fs.planet?.star;
            if (star == null) return;

            int mode = ExchangeLogic.GetMode(in frac);
            long epoch = PriceService.GetEpoch();
            double price = PriceService.GetPriceAt(star, epoch);
            double prevPrice = PriceService.GetPriceAt(star, epoch - 1);
            double deltaPct = prevPrice > 1e-5 ? (price - prevPrice) / prevPrice * 100.0 : 0.0;
            double tax = Math.Max(0.0, Math.Min(0.5, Plugin.TaxRate.Value));
            PriceService.GetQuotes(price, out double buyCost, out double sellYield);
            int photonCost = PriceService.GetEffectivePhotonCost(star, out int photonDiscountPct);
            float power = ExchangeLogic.GetPowerRatio(fs, in frac);
            double countdown = PriceService.GetSecondsUntilNextEpoch();
            var comp = ExchangeLogic.GetOrNullComponent(_boundFactory, _boundEntityId);
            bool limitOn = comp != null && comp.LimitEnabled;
            int limitMilli = comp != null ? comp.LimitPriceMilli : ExchangeComponent.DefaultLimitPriceMilli;
            int stackMode = comp != null ? ExchangeComponent.NormalizeStackMode(comp.OutputStackMode) : 0;

            long sig = UiRuntime.Mix(0, _boundEntityId);
            sig = UiRuntime.Mix(sig, star.index);
            sig = UiRuntime.Mix(sig, mode);
            sig = UiRuntime.Mix(sig, epoch);
            sig = UiRuntime.Mix(sig, (int)Math.Ceiling(countdown));
            sig = UiRuntime.Mix(sig, frac.fluidInputCount);
            sig = UiRuntime.Mix(sig, frac.fluidInputInc);
            sig = UiRuntime.Mix(sig, frac.productOutputCount);
            sig = UiRuntime.Mix(sig, frac.fluidOutputInc);
            sig = UiRuntime.Mix(sig, frac.progress);
            sig = UiRuntime.Mix(sig, (int)(power * 100f));
            sig = UiRuntime.Mix(sig, BitConverter.DoubleToInt64Bits(price));
            sig = UiRuntime.Mix(sig, photonCost);
            sig = UiRuntime.Mix(sig, limitOn ? 1 : 0);
            sig = UiRuntime.Mix(sig, limitMilli);
            sig = UiRuntime.Mix(sig, stackMode);
            sig = UiRuntime.Mix(sig, UiRuntime.CurrentLanguageRevision);
            sig = UiRuntime.Mix(sig, _clipboardBlueprint != null ? 1 : 0);

            if (!force && _hasSnapshot && sig == _lastSignature)
            {
                return;
            }
            _hasSnapshot = true;
            _lastSignature = sig;

            SetTitle(string.Format(L10N.T("光子证券交易所 #{0}", "Photon Stock Exchange #{0}"), _boundFracId));

            // Header
            string planetName = fs.planet?.displayName ?? string.Empty;
            double dist = UiRuntime.DistanceLy(GameMain.localStar, star);
            UiRuntime.SetText(_headerLeftTitle, $"{UiRuntime.StarDisplayName(star, 12)} · {planetName}");
            UiRuntime.SetText(_headerLeftSub, string.Format(
                L10N.T("距本星 {0:0.0} ly · 第 {1} 期 ({2})", "{0:0.0} ly away · Epoch {1} ({2})"),
                dist, epoch, UiRuntime.FormatCountdown(countdown)));

            bool powered = Plugin.RequirePower == null || !Plugin.RequirePower.Value || power > 0.1f;
            if (!powered)
            {
                UiRuntime.SetText(_headerPowerText, L10N.T("⚡ 未供电 0%", "⚡ No Power 0%"));
                StockPalette.Apply(_headerPowerText, StockTone.Warning);
                UiRuntime.SetText(_headerPowerSub, L10N.T("暂停结算", "Paused"));
            }
            else if (power < 0.99f)
            {
                UiRuntime.SetText(_headerPowerText, string.Format(L10N.T("⚡ 电力不足 {0:0}%", "⚡ Low Power {0:0}%"), power * 100f));
                StockPalette.Apply(_headerPowerText, StockTone.Gold);
                UiRuntime.SetText(_headerPowerSub, L10N.T("低速运转", "Throttled"));
            }
            else
            {
                UiRuntime.SetText(_headerPowerText, L10N.T("⚡ 已通电 100%", "⚡ Powered 100%"));
                StockPalette.Apply(_headerPowerText, StockTone.Positive);
                UiRuntime.SetText(_headerPowerSub, L10N.T("720 kW · 正常", "720 kW · OK"));
            }

            // Mode buttons
            string[] shortLabels = L10N.IsChinese
                ? new[] { "卖出能量币\n币 → 太阳帆", "买入能量币\n太阳帆 → 币", "兑换临界光子\n币 → 光子" }
                : new[] { "Sell Coins\nCoin → Sail", "Buy Coins\nSail → Coin", "Buy Photons\nCoin → Photon" };
            for (int i = 0; i < 3; i++)
            {
                var btn = _modeButtons[i];
                if (btn == null) continue;
                bool active = (int)ModeOrder[i] == mode;
                btn.WithLabelText(shortLabels[i]);
                if (btn.LabelText != null)
                {
                    btn.LabelText.color = StockPalette.Resolve(active ? StockTone.Title : StockTone.Body);
                }
                if (btn.UiButton != null) btn.UiButton.highlighted = active;
                if (_modeAccents[i] != null) _modeAccents[i].gameObject.SetActive(active);
            }

            // Core Card
            int inId = ExchangeLogic.ModeInputItem(mode);
            int outId = ExchangeLogic.ModeOutputItem(mode);
            ItemProto inProto = LDB.items.Select(inId);
            ItemProto outProto = LDB.items.Select(outId);

            UiRuntime.SetText(_coreTitle, L10N.T("传送带实时兑换中枢（点槽可安全取回缓冲）", "Live Exchange Hub (click slot to take buffer)"));
            int effStack = ExchangeLogic.ResolveOutputStackSize(comp);
            UiRuntime.SetText(_throughputText, string.Format(L10N.T("集装 {0} 叠输出", "{0}x stack out"), effStack));

            if (inId != _lastModeInputId || _inSlot != null)
            {
                _inSlot?.SetStack(inProto, frac.fluidInputCount, frac.fluidInputInc);
                _lastModeInputId = inId;
            }
            if (outId != _lastModeOutputId || _outSlot != null)
            {
                _outSlot?.SetStack(outProto, frac.productOutputCount, frac.fluidOutputInc);
                _lastModeOutputId = outId;
            }

            if (_inBar != null) _inBar.Progress = Mathf.Clamp01(frac.fluidInputCount / (float)ExchangeLogic.MaxPendingInput);
            if (_outBar != null) _outBar.Progress = Mathf.Clamp01(frac.productOutputCount / (float)ExchangeLogic.MaxOutputBuffer);
            UiRuntime.SetText(_inCountText, $"{UiRuntime.FormatCount(frac.fluidInputCount)} / 20k");
            UiRuntime.SetText(_outCountText, $"{frac.productOutputCount} / {ExchangeLogic.MaxOutputBuffer}");

            if (mode == (int)TradeMode.SellSails)
            {
                UiRuntime.SetText(_rateMainText, string.Format(L10N.T("1 币 → {0:0.000} 帆", "1 Coin → {0:0.000} Sails"), sellYield));
                UiRuntime.SetText(_rateSubText, string.Format(
                    L10N.T("基准 {0:0.00} ({1:+0.0;-0.0;0.0}%) · 税 {2:0.0}%", "Base {0:0.00} ({1:+0.0;-0.0;0.0}%) · Tax {2:0.0}%"),
                    price, deltaPct, tax * 100.0));
                if (_progBar != null) _progBar.Progress = Mathf.Clamp01((frac.progress % 1000) / 1000f);
                UiRuntime.SetText(_progLabelText, string.Format(
                    L10N.T("千分位累计：{0} / 1,000 毫帆", "Milli-sail progress: {0} / 1,000"),
                    frac.progress));
                UiRuntime.SetText(_symNoteText, L10N.T("对称千分位结算 · 左键点槽取回缓冲", "Symmetric milli-unit settlement"));
                UiRuntime.SetText(_limitLabelText, L10N.T("启用限价单：税后收益 ≥", "Limit order: yield ≥"));
            }
            else if (mode == (int)TradeMode.BuySails)
            {
                UiRuntime.SetText(_rateMainText, string.Format(L10N.T("{0:0.000} 帆 → 1 币", "{0:0.000} Sails → 1 Coin"), buyCost));
                UiRuntime.SetText(_rateSubText, string.Format(
                    L10N.T("基准 {0:0.00} ({1:+0.0;-0.0;0.0}%) · 税 {2:0.0}%", "Base {0:0.00} ({1:+0.0;-0.0;0.0}%) · Tax {2:0.0}%"),
                    price, deltaPct, tax * 100.0));
                if (_progBar != null) _progBar.Progress = Mathf.Clamp01((frac.progress % 1000) / 1000f);
                UiRuntime.SetText(_progLabelText, string.Format(
                    L10N.T("千分位累计：{0} / 1,000 毫币", "Milli-coin progress: {0} / 1,000"),
                    frac.progress));
                UiRuntime.SetText(_symNoteText, L10N.T("买入已启用对称千分位累计，无阶梯暴税", "No ceiling tax spike on buy"));
                UiRuntime.SetText(_limitLabelText, L10N.T("启用限价单：税后成本 ≤", "Limit order: cost ≤"));
            }
            else
            {
                int basePhoton = Math.Max(1, Plugin.PhotonCoinCost.Value);
                UiRuntime.SetText(_rateMainText, string.Format(L10N.T("{0} 币 → 1 光子", "{0} Coins → 1 Photon"), photonCost));
                string discountStr = photonDiscountPct > 0
                    ? string.Format(L10N.T("（戴森球折扣 -{0}%，原价 {1}）", " (Dyson -{0}%, base {1})"), photonDiscountPct, basePhoton)
                    : L10N.T("（免税固定汇率）", " (Tax free fixed rate)");
                UiRuntime.SetText(_rateSubText, discountStr);
                float ratio = Mathf.Clamp01(frac.fluidInputCount / (float)Math.Max(1, photonCost));
                if (_progBar != null) _progBar.Progress = ratio;
                UiRuntime.SetText(_progLabelText, string.Format(
                    L10N.T("输入备料：{0} / {1} 能量币", "Input ready: {0} / {1} coins"),
                    Math.Min(frac.fluidInputCount, photonCost), photonCost));
                UiRuntime.SetText(_symNoteText, L10N.T("实时读取 PhotonCoinCost 与本星系戴森球折扣", "Dynamic PhotonCoinCost & Dyson discount"));
                UiRuntime.SetText(_limitLabelText, L10N.T("固定汇率免税（无限价条件）", "Fixed tax-free rate (no limit)"));
            }

            // Automation badge
            bool limitOk = ExchangeLogic.IsLimitSatisfied(comp, mode, price, tax);
            if (!powered)
            {
                SetBadge(L10N.T("● 未供电 · 已暂停", "● No Power · Paused"), StockTone.Warning,
                    new Color(0.28f, 0.09f, 0.09f, 0.85f), new Color(0.91f, 0.42f, 0.39f, 0.5f));
            }
            else if (mode == (int)TradeMode.BuyPhotons)
            {
                SetBadge(L10N.T("● 固定汇率 · 持续兑换", "● Fixed Rate · Active"), StockTone.Positive,
                    new Color(0.07f, 0.20f, 0.15f, 0.85f), new Color(0.32f, 0.81f, 0.51f, 0.5f));
            }
            else if (limitOk)
            {
                SetBadge(L10N.T("● 价格达标 · 结算中", "● Target Met · Trading"), StockTone.Positive,
                    new Color(0.07f, 0.20f, 0.15f, 0.85f), new Color(0.32f, 0.81f, 0.51f, 0.5f));
            }
            else
            {
                SetBadge(L10N.T("● 挂单等待 · 未达限价", "● Limit Waiting"), StockTone.Gold,
                    new Color(0.24f, 0.18f, 0.06f, 0.85f), new Color(0.92f, 0.63f, 0.24f, 0.55f));
            }

            // Sync inputs without triggering loop
            _suppressUiEvents = true;
            try
            {
                if (_limitCheck != null)
                {
                    _limitCheck.Checked = limitOn;
                    _limitCheck.WithEnable(mode != (int)TradeMode.BuyPhotons && comp != null);
                }
                if (_limitField != null && (_limitField.Field == null || !_limitField.Field.isFocused))
                {
                    _limitField.SetNumber(limitMilli / 1000.0);
                }
                if (_stackCombo != null)
                {
                    _stackCombo.WithItems(L10N.IsChinese ? StackLabelsCn : StackLabelsEn);
                    int idx = stackMode == 1 ? 1 : stackMode == 2 ? 2 : stackMode == 4 ? 3 : 0;
                    _stackCombo.WithIndex(idx);
                }
                if (_pasteBtn != null && _pasteBtn.UiButton != null)
                {
                    _pasteBtn.UiButton.button.interactable = _clipboardBlueprint != null;
                }
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void SetBadge(string text, StockTone tone, Color bg, Color border)
        {
            UiRuntime.SetText(_orderBadgeText, text);
            StockPalette.Apply(_orderBadgeText, tone);
            if (_orderBadgeBg != null) _orderBadgeBg.color = bg;
        }

        private void OnModeClicked(TradeMode mode)
        {
            if (_boundFactory?.factorySystem == null) return;
            bool ok = ExchangeLogic.SetMode(_boundFactory.factorySystem, _boundFracId, mode, GameMain.mainPlayer);
            if (!ok)
            {
                UiTips.Popup(L10N.T("背包空间不足，未能退回全部缓冲，已取消切换模式（不丢物）",
                    "Inventory full: could not refund all buffers. Mode switch cancelled safely."));
            }
            Refresh(force: true);
        }

        private void OnRefundSlotClicked(bool isInput)
        {
            if (_boundFactory?.factorySystem == null) return;
            int taken = ExchangeLogic.RefundSlot(_boundFactory.factorySystem, _boundFracId, isInput, GameMain.mainPlayer);
            if (taken > 0)
            {
                UiTips.Popup(string.Format(L10N.T("已取回 {0} 件缓冲物品", "Retrieved {0} buffered items"), taken));
            }
            Refresh(force: true);
        }

        private void OnRefundBothClicked()
        {
            if (_boundFactory?.factorySystem == null) return;
            int t1 = ExchangeLogic.RefundSlot(_boundFactory.factorySystem, _boundFracId, true, GameMain.mainPlayer);
            int t2 = ExchangeLogic.RefundSlot(_boundFactory.factorySystem, _boundFracId, false, GameMain.mainPlayer);
            int total = t1 + t2;
            if (total > 0)
            {
                UiTips.Popup(string.Format(L10N.T("已安全取回 {0} 件缓冲物品", "Safely retrieved {0} buffered items"), total));
            }
            else
            {
                UiTips.Popup(L10N.T("无可取回物品或背包已满", "No items to retrieve or inventory is full"));
            }
            Refresh(force: true);
        }

        private void OnLimitToggleChanged(bool isChecked)
        {
            if (_suppressUiEvents) return;
            var comp = ExchangeLogic.GetOrNullComponent(_boundFactory, _boundEntityId);
            if (comp != null)
            {
                comp.LimitEnabled = isChecked;
            }
            Refresh(force: true);
        }

        private void OnLimitValueCommitted(string _)
        {
            if (_suppressUiEvents || _limitField == null) return;
            var comp = ExchangeLogic.GetOrNullComponent(_boundFactory, _boundEntityId);
            if (comp == null) return;
            if (_limitField.Number is double v)
            {
                comp.LimitPriceMilli = ExchangeComponent.ClampLimit((int)Math.Round(v * 1000.0));
            }
            Refresh(force: true);
        }

        private void OnStackChanged(int index)
        {
            if (_suppressUiEvents) return;
            var comp = ExchangeLogic.GetOrNullComponent(_boundFactory, _boundEntityId);
            if (comp == null) return;
            comp.OutputStackMode = index == 1 ? 1 : index == 2 ? 2 : index == 3 ? 4 : 0;
            Refresh(force: true);
        }

        private void OnCopyConfigClicked()
        {
            if (_boundFactory?.factorySystem == null) return;
            if (!ExchangeLogic.TryGetExchange(_boundFactory.factorySystem, _boundFracId, out var frac)) return;
            int mode = ExchangeLogic.GetMode(in frac);
            var comp = ExchangeLogic.GetOrNullComponent(_boundFactory, _boundEntityId);
            _clipboardBlueprint = comp != null
                ? comp.ToBlueprintData(mode)
                : new[] { mode, 0, ExchangeComponent.DefaultLimitPriceMilli, 0 };
            UiTips.Popup(L10N.T("已复制交易所配置", "Exchange config copied"));
            Refresh(force: true);
        }

        private void OnPasteConfigClicked()
        {
            if (_clipboardBlueprint == null || _boundFactory == null) return;
            ExchangeLogic.ApplyBlueprintConfig(_boundFactory, _boundEntityId, _clipboardBlueprint);
            UiTips.Popup(L10N.T("已粘贴配置到本交易所", "Config pasted to this exchange"));
            Refresh(force: true);
        }
    }
}
