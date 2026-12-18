using System;
using DSPCore;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace StockExchange
{
    /// <summary>
    /// 交易所建筑窗口：DSPCore 通用 UI 重制版（替代旧版对原版 UIFractionatorWindow 的换皮补丁 + IMGUI 单塔面板）。
    /// 玩家点击交易所建筑时，原版 UIFractionatorWindow 只负责检视状态机（它的根节点被隐藏，不再改动其任何控件），
    /// 界面由本窗口显示：供电状态、当前模式、基准价、税后买卖价、光子兑换、仓内缓冲，以及三个真正的 UGUI 模式按钮。
    /// 关闭本窗口会调用原版 ShutFractionatorWindow 结束检视；原版检视窗口自己关闭时本窗口在 _OnUpdate 里同步关闭。
    /// </summary>
    internal sealed class ExchangeWindow : UiWindow
    {
        internal static ExchangeWindow Current;

        private const float WindowW = 704f;
        private const float WindowH = 302f;
        private const float ContentLeft = 16f;
        private const float ButtonTop = 226f;
        private const float ButtonH = 30f;

        private static readonly TradeMode[] ModeOrder = { TradeMode.SellSails, TradeMode.BuySails, TradeMode.BuyPhotons };

        private Text _statusLine;
        private Text _baseLine;
        private Text _buyLine;
        private Text _sellLine;
        private Text _photonLine;
        private Text _bufferLine;
        private Text _switchHint;
        private Text _footHint;
        private readonly UiFlatButton[] _modeButtons = new UiFlatButton[3];

        private bool _hasSnapshot;
        private long _lastSignature = long.MinValue;
        private string _lastTitle = string.Empty;

        internal static ExchangeWindow EnsureCreated()
        {
            if (Current != null && !Current.destroyed)
            {
                return Current;
            }
            if (!UiRuntime.CanCreateWindows())
            {
                return null;
            }
            ExchangeWindow win = UiWindowManager.CreateWindow<ExchangeWindow>(
                "stockexchange-exchange-window",
                L10N.T("光子证券交易所", "Photon Stock Exchange"));
            if (win == null)
            {
                return null;
            }
            Current = win;
            win.PlaceInitial();
            return win;
        }

        /// <summary>由原版 UIFractionatorWindow._OnOpen 的后置补丁调用：交易所建筑打开时改开本窗口。</summary>
        internal static void OpenForCurrent()
        {
            ExchangeWindow win = EnsureCreated();
            if (win == null)
            {
                return;
            }
            if (!win.active)
            {
                win.Open();
            }
            else
            {
                win.transform.SetAsLastSibling();
                try
                {
                    win.Refresh(true);
                }
                catch (Exception e)
                {
                    Plugin.LogError("exchange window refresh failed", e);
                }
            }
        }

        internal static void Destroy()
        {
            ExchangeWindow win = Current;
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

        /// <summary>首次创建时避让左上角的行情窗口（旧版单塔面板同样在行情显示时下移）；之后保留玩家拖动的位置。</summary>
        private void PlaceInitial()
        {
            try
            {
                RectTransform root = GetComponent<RectTransform>();
                RectTransform parent = root.parent as RectTransform;
                MarketWindow.GetParentSize(parent, out float pw, out float ph);
                root.anchoredPosition = new Vector2(
                    -pw * 0.5f + WindowW * 0.5f + 592f,
                    ph * 0.5f - WindowH * 0.5f - 16f);
            }
            catch (Exception e)
            {
                Plugin.LogError("place exchange window failed", e);
            }
        }

        protected override void _OnCreate()
        {
            try
            {
                RectTransform root = GetComponent<RectTransform>();
                root.sizeDelta = new Vector2(WindowW, WindowH);
                float contentW = WindowW - 32f;

                _statusLine = UiPageLayout.AddCenteredText(root, string.Empty, 15, UiTextTone.Gold,
                    TextAnchor.MiddleLeft, ContentLeft, 46f, contentW, 24f, "exchange-status-line");
                _baseLine = UiPageLayout.AddCenteredText(root, string.Empty, 14, UiTextTone.Body,
                    TextAnchor.MiddleLeft, ContentLeft, 76f, contentW, 20f, "exchange-base-line");
                _buyLine = UiPageLayout.AddCenteredText(root, string.Empty, 14, UiTextTone.Body,
                    TextAnchor.MiddleLeft, ContentLeft, 100f, contentW, 20f, "exchange-buy-line");
                _sellLine = UiPageLayout.AddCenteredText(root, string.Empty, 14, UiTextTone.Body,
                    TextAnchor.MiddleLeft, ContentLeft, 124f, contentW, 20f, "exchange-sell-line");
                _photonLine = UiPageLayout.AddCenteredText(root, string.Empty, 14, UiTextTone.Body,
                    TextAnchor.MiddleLeft, ContentLeft, 148f, contentW, 20f, "exchange-photon-line");
                _bufferLine = UiPageLayout.AddCenteredText(root, string.Empty, 13, UiTextTone.Muted,
                    TextAnchor.MiddleLeft, ContentLeft, 174f, contentW, 18f, "exchange-buffer-line");
                _switchHint = UiPageLayout.AddCenteredText(root, string.Empty, 13, UiTextTone.Muted,
                    TextAnchor.MiddleLeft, ContentLeft, 200f, contentW, 18f, "exchange-switch-hint");

                _modeButtons[0] = CreateModeButton(root, "exchange-mode-sell", ContentLeft, 212f,
                    delegate { OnModeClicked(TradeMode.SellSails); });
                _modeButtons[1] = CreateModeButton(root, "exchange-mode-buy", ContentLeft + 212f + 8f, 212f,
                    delegate { OnModeClicked(TradeMode.BuySails); });
                _modeButtons[2] = CreateModeButton(root, "exchange-mode-photons", ContentLeft + 212f + 8f + 212f + 8f, 232f,
                    delegate { OnModeClicked(TradeMode.BuyPhotons); });

                _footHint = UiPageLayout.AddCenteredText(root, string.Empty, 12, UiTextTone.Muted,
                    TextAnchor.MiddleLeft, ContentLeft, 268f, contentW, 18f, "exchange-foot-hint");
            }
            catch (Exception e)
            {
                Plugin.LogError("create exchange window failed", e);
            }
        }

        private UiFlatButton CreateModeButton(RectTransform root, string objectName, float left, float width, UnityAction onClick)
        {
            UiFlatButton button = AddFlatButton(left, ButtonTop + ButtonH * 0.5f, root, string.Empty, 15, objectName, onClick);
            if (button != null)
            {
                button.WithSize(width, ButtonH);
                UiRectTransformUtils.NormalizeRectWithTopLeft(button, left, ButtonTop, root);
            }
            return button;
        }

        protected override void _OnOpen()
        {
            try
            {
                Refresh(true);
            }
            catch (Exception e)
            {
                Plugin.LogError("exchange window open failed", e);
            }
        }

        protected override void _OnUpdate()
        {
            try
            {
                if (!TryGetTarget(out _, out _))
                {
                    // 原版检视窗口已被 Esc / 切换目标 / 建筑消失关闭：同步关闭本窗口（不再回调 ShutFractionatorWindow）。
                    Close();
                    return;
                }
                Refresh(false);
            }
            catch (Exception e)
            {
                Plugin.LogError("exchange window update failed", e);
            }
        }

        protected override void _OnClose()
        {
            try
            {
                // 玩家点本窗口的关闭按钮时，原版检视状态机仍在运行：结束原版检视（与旧版红 X 一致）。
                // 若原版窗口已经关闭，或目标已切换成普通分馏塔，则不能误关原版窗口。
                if (!GameMain.isRunning || UIRoot.instance == null)
                {
                    return;
                }
                UIGame ui = UIRoot.instance.uiGame;
                if (ui == null)
                {
                    return;
                }
                UIFractionatorWindow window = ui.fractionatorWindow;
                if (window != null && window.active &&
                    ExchangeLogic.TryGetExchange(window.factorySystem, window.fractionatorId, out _))
                {
                    ui.ShutFractionatorWindow();
                }
            }
            catch (Exception e)
            {
                Plugin.LogError("exchange window close failed", e);
            }
        }

        private static bool TryGetTarget(out UIFractionatorWindow window, out FractionatorComponent frac)
        {
            frac = default(FractionatorComponent);
            window = UiRuntime.GetOpenFractionatorWindow();
            if (window == null)
            {
                return false;
            }
            return ExchangeLogic.TryGetExchange(window.factorySystem, window.fractionatorId, out frac);
        }

        private void Refresh(bool force)
        {
            if (!TryGetTarget(out UIFractionatorWindow window, out FractionatorComponent frac))
            {
                return;
            }
            // 兜底：原版分馏塔窗口根节点保持隐藏（active 状态机由原版维护，不碰任何原版控件）。
            if (window.gameObject.activeSelf)
            {
                window.gameObject.SetActive(false);
            }
            FactorySystem fs = window.factorySystem;
            StarData star = fs.planet != null ? fs.planet.star : null;
            if (star == null || _statusLine == null)
            {
                return;
            }

            int fracId = window.fractionatorId;
            int mode = ExchangeLogic.GetMode(in frac);
            double price = PriceService.GetPrice(star);
            PriceService.GetQuotes(price, out int sailsPerCoin, out double sailsPerCoinSold);
            int photonCost = Math.Max(1, Plugin.PhotonCoinCost.Value);
            int pending = frac.fluidInputCount;
            int buffered = frac.productOutputCount;
            float power = ExchangeLogic.GetPowerRatio(fs, in frac);

            long signature = ComputeSignature(fracId, star.index, mode, pending, buffered, power, price, sailsPerCoin, sailsPerCoinSold, photonCost);
            if (!force && _hasSnapshot && signature == _lastSignature)
            {
                return;
            }
            _hasSnapshot = true;
            _lastSignature = signature;

            string title = string.Format(L10N.T("光子证券交易所 #{0} · {1}", "Photon Stock Exchange #{0} · {1}"), fracId, MarketWindow.ShortName(star));
            if (!string.Equals(_lastTitle, title, StringComparison.Ordinal))
            {
                _lastTitle = title;
                SetTitle(title);
            }

            string status = power <= 0.1f ? L10N.T("未供电", "No power")
                : (power < 0.99f ? L10N.T("电力不足", "Low power") : L10N.T("已通电", "Powered"));

            MarketWindow.SetText(_statusLine, string.Format(L10N.T("状态：{0}    模式：{1}", "Status: {0}    Mode: {1}"), status, ExchangeLogic.ModeName(mode)));
            MarketWindow.SetText(_baseLine, string.Format(L10N.T("基准价：1 能量币 = {0:0.00} 太阳帆", "Base price: 1 coin = {0:0.00} sails"), price));
            MarketWindow.SetText(_buyLine, string.Format(L10N.T("税后：买币 {0} 帆 = 1 币", "After tax: buy {0} sails = 1 coin"), sailsPerCoin));
            MarketWindow.SetText(_sellLine, string.Format(L10N.T("税后：卖币 1 币 = {0:0.000} 帆", "After tax: sell 1 coin = {0:0.000} sails"), sailsPerCoinSold));
            MarketWindow.SetText(_photonLine, string.Format(L10N.T("兑换光子：{0} 能量币 = 1 光子（不计税）", "Photons: {0} coins = 1 photon (tax free)"), photonCost));
            MarketWindow.SetText(_bufferLine, string.Format(L10N.T("仓内：输入 {0} 件 ｜ 产出 {1} 件", "Buffered: input {0}  |  output {1}"), pending, buffered));
            MarketWindow.SetText(_switchHint, L10N.T("切换模式（仓内物品会退还给你）：", "Switch mode (buffered items are refunded to you):"));
            MarketWindow.SetText(_footHint, L10N.T("两侧传送带进货，中间传送带出货（无延迟）。", "Side belts = input, middle belt = output (no delay)."));

            UpdateModeButtons(mode);
        }

        private void UpdateModeButtons(int mode)
        {
            for (int i = 0; i < ModeOrder.Length && i < _modeButtons.Length; i++)
            {
                UiFlatButton button = _modeButtons[i];
                if (button == null)
                {
                    continue;
                }
                bool selected = (int)ModeOrder[i] == mode;
                string label = ModeButtonLabel(ModeOrder[i]);
                button.SetLabelText(selected ? "> " + label + " <" : label);
                if (button.labelText != null)
                {
                    button.labelText.color = UiTextStyle.ResolveColor(selected ? UiTextTone.Title : UiTextTone.Body);
                }
                // 原版 UIButton 每帧按 transitions 重置子文本颜色；highlighted 才是它自己的选中态开关。
                if (button.uiButton != null)
                {
                    button.uiButton.highlighted = selected;
                }
            }
        }

        private static string ModeButtonLabel(TradeMode mode)
        {
            if (mode == TradeMode.SellSails)
            {
                return L10N.T("卖出币（币→帆）", "Sell coins (coins->sails)");
            }
            if (mode == TradeMode.BuySails)
            {
                return L10N.T("买入币（帆→币）", "Buy coins (sails->coins)");
            }
            return L10N.T("兑换光子（币→光子）", "Buy photons (coins->photons)");
        }

        private void OnModeClicked(TradeMode mode)
        {
            try
            {
                if (!TryGetTarget(out UIFractionatorWindow window, out _))
                {
                    return;
                }
                Plugin.LogInfo("[ui] click mode button " + mode);
                ExchangeLogic.SetMode(window.factorySystem, window.fractionatorId, mode, GameMain.mainPlayer);
                Refresh(true);
            }
            catch (Exception e)
            {
                Plugin.LogError("exchange mode click failed", e);
            }
        }

        private static long ComputeSignature(int fracId, int starIndex, int mode, int pending, int buffered, float power,
            double price, int need, double sold, int photonCost)
        {
            long h = Mix(0, fracId);
            h = Mix(h, starIndex);
            h = Mix(h, mode);
            h = Mix(h, pending);
            h = Mix(h, buffered);
            h = Mix(h, BitConverter.DoubleToInt64Bits((double)power));
            h = Mix(h, BitConverter.DoubleToInt64Bits(price));
            h = Mix(h, need);
            h = Mix(h, BitConverter.DoubleToInt64Bits(sold));
            h = Mix(h, photonCost);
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
    }
}
