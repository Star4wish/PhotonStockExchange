using System;
using DSPCore;
using UnityEngine;

namespace StockExchange
{
    /// <summary>
    /// DSPCore 通用 UI（UGUI）运行时入口：
    ///   - DSPCore KeyBind 回调开关行情 / K 线窗口；
    ///   - DSPCore Lifecycle.OnUpdate 每帧驱动交易结算与 Esc 关闭；
    ///   - 窗口本体全部是 DSPCore.UiWindow 子类（MarketWindow / ChartWindow / ExchangeWindow）。
    /// 不再使用任何 IMGUI（OnGUI / GUIStyle / GUI.DrawTexture）或手写鼠标命中矩形。
    /// </summary>
    internal static class UiRuntime
    {
        internal static void UpdateRuntime()
        {
            try
            {
                if (GameMain.data != null)
                {
                    ExchangeLogic.TickAll();
                }
                HandleEscape();
            }
            catch (Exception e)
            {
                Plugin.LogError("ui runtime update failed", e);
            }
        }

        /// <summary>DSPCore KeyBind 回调：交易所行情（默认 Alt+3），与 K 线窗口互斥。</summary>
        internal static void ToggleMarketPanel()
        {
            try
            {
                if (!CanCreateWindows())
                {
                    return;
                }
                MarketWindow win = MarketWindow.Current;
                if (win != null && win.active)
                {
                    win.Close();
                    return;
                }
                win = MarketWindow.EnsureCreated();
                if (win == null)
                {
                    return;
                }
                ChartWindow.CloseIfOpen();
                win.Open();
            }
            catch (Exception e)
            {
                Plugin.LogError("toggle market window failed", e);
            }
        }

        /// <summary>DSPCore KeyBind 回调：能量币 K 线（默认 Alt+4），与行情窗口互斥。</summary>
        internal static void ToggleChartPanel()
        {
            try
            {
                if (!CanCreateWindows())
                {
                    return;
                }
                ChartWindow win = ChartWindow.Current;
                if (win != null && win.active)
                {
                    win.Close();
                    return;
                }
                win = ChartWindow.EnsureCreated();
                if (win == null)
                {
                    return;
                }
                MarketWindow.CloseIfOpen();
                win.Open();
            }
            catch (Exception e)
            {
                Plugin.LogError("toggle chart window failed", e);
            }
        }

        /// <summary>插件销毁 / DSPCore Lifecycle.OnDestroyed：关闭本模组登记的窗口。</summary>
        internal static void Shutdown()
        {
            try
            {
                ExchangeWindow.Destroy();
                MarketWindow.Destroy();
                ChartWindow.Destroy();
            }
            catch (Exception e)
            {
                Plugin.LogError("ui shutdown failed", e);
            }
        }

        private static void HandleEscape()
        {
            if (!Input.GetKeyDown(KeyCode.Escape))
            {
                return;
            }
            // 旧版 IMGUI 面板的 Esc 行为保持不变：优先关闭行情、其次 K 线。
            // 交易所窗口是原版建筑检视窗口的替代界面：Esc 交给原版 UIGame 关闭 UIFractionatorWindow，
            // ExchangeWindow 在 _OnUpdate 中检测到原版检视窗口已关闭后同步关闭自己。
            if (MarketWindow.CloseIfOpen())
            {
                return;
            }
            ChartWindow.CloseIfOpen();
        }

        /// <summary>DSPCore UI 模板是否已在游戏内就绪（绝不在插件 Awake / 主菜单阶段创建窗口）。</summary>
        internal static bool CanCreateWindows()
        {
            UIRoot root = UIRoot.instance;
            if (root == null)
            {
                return false;
            }
            UIGame ui = root.uiGame;
            if (ui == null || ui.inserterWindow == null || ui.tankWindow == null || ui.assemblerWindow == null)
            {
                return false;
            }
            return UiWindowManager.Initialized;
        }

        /// <summary>当前处于打开状态的原版分馏塔窗口（未打开或正在关闭时返回 null）。</summary>
        internal static UIFractionatorWindow GetOpenFractionatorWindow()
        {
            try
            {
                UIRoot root = UIRoot.instance;
                UIGame uiGame = root != null ? root.uiGame : null;
                if (uiGame == null)
                {
                    return null;
                }
                UIFractionatorWindow window = uiGame.fractionatorWindow;
                if (window == null || !window.active || window.fractionatorId <= 0 || window.factorySystem == null)
                {
                    return null;
                }
                return window;
            }
            catch
            {
                return null;
            }
        }
    }
}
