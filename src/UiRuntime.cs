using System;
using DSPCore;
using UnityEngine;
using UnityEngine.UI;

namespace StockExchange
{
    /// <summary>防 5x HDR 过曝校准色板（与 DSPCore 0.3.0 UiPageLayout / 设计原型完全一致，绕开 DSPCore 0.3.0 中 UiTextTone 误标 internal 的可见性问题）。</summary>
    internal enum StockTone
    {
        Body,
        Title,
        Muted,
        Accent,
        Positive,
        Warning,
        Gold,
    }

    internal static class StockPalette
    {
        internal static readonly Color Body = new Color(0.76f, 0.83f, 0.88f, 0.95f);
        internal static readonly Color Title = new Color(0.84f, 0.90f, 0.94f, 0.96f);
        internal static readonly Color Muted = new Color(0.494f, 0.596f, 0.678f, 1f);
        internal static readonly Color Accent = new Color(0.38f, 0.75f, 0.89f, 0.96f);
        internal static readonly Color Positive = new Color(0.34f, 0.78f, 0.50f, 0.96f);
        internal static readonly Color Warning = new Color(0.88f, 0.44f, 0.40f, 0.96f);
        internal static readonly Color Gold = new Color(0.88f, 0.72f, 0.38f, 0.96f);

        internal static readonly Color CardFill = new Color(0.067f, 0.110f, 0.169f, 0.78f);
        internal static readonly Color FooterFill = new Color(0.047f, 0.075f, 0.118f, 0.85f);
        internal static readonly Color CardBorder = new Color(0.541f, 0.706f, 0.800f, 0.24f);
        internal static readonly Color HeaderBorder = new Color(0.380f, 0.784f, 0.933f, 0.45f);
        internal static readonly Color CardHeaderSep = new Color(0.541f, 0.706f, 0.800f, 0.16f);
        internal static readonly Color RowDivider = new Color(0.541f, 0.706f, 0.800f, 0.12f);
        internal static readonly Color StrongAccent = new Color(0.922f, 0.631f, 0.239f, 1f);
        internal static readonly Color NavAccent = new Color(0.353f, 0.776f, 0.933f, 1f);

        internal static Color Resolve(StockTone tone)
        {
            switch (tone)
            {
                case StockTone.Title: return Title;
                case StockTone.Muted: return Muted;
                case StockTone.Accent: return Accent;
                case StockTone.Positive: return Positive;
                case StockTone.Warning: return Warning;
                case StockTone.Gold: return Gold;
                default: return Body;
            }
        }

        internal static void Apply(Text target, StockTone tone)
        {
            if (target != null) target.color = Resolve(tone);
        }
    }

    /// <summary>完全基于 DSPCore 0.3.0 公开 API（Ui.*）与 UGUI 原语的轻量布局助手。</summary>
    internal static class StockUi
    {
        internal static void NormalizeTopLeft(RectTransform rt, float left, float top)
        {
            if (rt == null) return;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(left, -top);
        }

        internal static void NormalizeTopLeft(Component comp, float left, float top)
        {
            if (comp != null) NormalizeTopLeft(comp.GetComponent<RectTransform>(), left, top);
        }

        internal static RectTransform CreateFlatPanel(
            RectTransform parent, float left, float top, float width, float height,
            string name, Color fillColor, bool showFrame = false, Color? frameColor = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            NormalizeTopLeft(rt, left, top);
            rt.sizeDelta = new Vector2(width, height);
            var img = go.GetComponent<Image>();
            img.color = fillColor;
            img.raycastTarget = false;

            if (showFrame)
            {
                Color fc = frameColor ?? StockPalette.CardBorder;
                AddHorizontalDivider(rt, 0f, 0f, width, fc, 1f, name + "-ft");
                AddHorizontalDivider(rt, 0f, height - 1f, width, fc, 1f, name + "-fb");
                AddVerticalDivider(rt, 0f, 0f, height, fc, 1f, name + "-fl");
                AddVerticalDivider(rt, width - 1f, 0f, height, fc, 1f, name + "-fr");
            }
            return rt;
        }

        internal static RectTransform CreateContentCard(
            RectTransform parent, float left, float top, float width, float height,
            string name, bool showAccent = false)
        {
            var rt = CreateFlatPanel(parent, left, top, width, height, name,
                StockPalette.CardFill, showFrame: true, frameColor: StockPalette.CardBorder);
            if (showAccent)
            {
                CreateFlatPanel(rt, 0f, 0f, 3f, height, name + "-accent", StockPalette.StrongAccent);
            }
            return rt;
        }

        internal static RectTransform CreateFooterCard(
            RectTransform parent, float left, float top, float width, float height, string name)
        {
            return CreateFlatPanel(parent, left, top, width, height, name,
                StockPalette.FooterFill, showFrame: true, frameColor: StockPalette.RowDivider);
        }

        internal static RectTransform AddHorizontalDivider(
            RectTransform parent, float left, float top, float width,
            Color? color = null, float thickness = 1f, string name = "h-div")
        {
            return CreateFlatPanel(parent, left, top, width, thickness, name, color ?? StockPalette.RowDivider);
        }

        internal static RectTransform AddVerticalDivider(
            RectTransform parent, float left, float top, float height,
            Color? color = null, float thickness = 1f, string name = "v-div")
        {
            return CreateFlatPanel(parent, left, top, thickness, height, name, color ?? StockPalette.RowDivider);
        }

        internal static Text AddText(
            RectTransform parent, float left, float top, float width, float height,
            string text, int fontSize, Color color,
            TextAnchor align = TextAnchor.MiddleLeft, string name = "text")
        {
            Text t = Ui.Text(parent, left, top + height * 0.5f, text ?? string.Empty, fontSize, name);
            if (t != null)
            {
                t.material = null;
                var rt = t.rectTransform;
                NormalizeTopLeft(rt, left, top);
                rt.sizeDelta = new Vector2(width, height);
                t.alignment = align;
                t.color = color;
                t.horizontalOverflow = HorizontalWrapMode.Wrap;
                t.verticalOverflow = VerticalWrapMode.Overflow;
                t.raycastTarget = false;
            }
            return t;
        }

        /// <summary>剥离整棵子树上的 5x HDR 文字材质（widget-text-alpha-5x），避免霓虹过曝。</summary>
        internal static void StripBloom(Component root)
        {
            if (root == null) return;
            Text[] texts = root.GetComponentsInChildren<Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                Text txt = texts[i];
                if (txt != null && txt.material != null)
                {
                    txt.material = null;
                }
            }
        }
    }

    /// <summary>
    /// DSPCore 0.3.0 UI 运行时入口与共享工具（v0.3.0）。
    /// 不再驱动模拟 tick（已收口至 InternalUpdate Prefix），不再手写 Esc 拦截（交给 DSPCore 统一 E/Esc 优先级栈）。
    /// </summary>
    internal static class UiRuntime
    {
        internal static int CurrentLanguageRevision
        {
            get
            {
                try
                {
                    return Localization.CurrentLanguageLCID;
                }
                catch
                {
                    return 0;
                }
            }
        }

        internal static void ToggleTerminalWindow()
        {
            try
            {
                if (!CanCreateWindows()) return;
                StockTerminalWindow win = StockTerminalWindow.Current;
                if (win != null && !win.destroyed && win.active)
                {
                    win.Close();
                    return;
                }
                win = StockTerminalWindow.EnsureCreated();
                win?.Open();
            }
            catch (Exception e)
            {
                Plugin.LogError("toggle stock terminal failed", e);
            }
        }

        internal static void OpenTerminalForStar(StarData star)
        {
            try
            {
                if (!CanCreateWindows()) return;
                StockTerminalWindow win = StockTerminalWindow.EnsureCreated();
                if (win == null) return;
                if (!win.active) win.Open();
                win.FocusStar(star);
            }
            catch (Exception e)
            {
                Plugin.LogError("open terminal for star failed", e);
            }
        }

        internal static void ToggleMiniTicker()
        {
            try
            {
                if (!CanCreateWindows()) return;
                MiniTickerOverlay win = MiniTickerOverlay.Current;
                if (win != null && !win.destroyed && win.active)
                {
                    win.Close();
                    return;
                }
                win = MiniTickerOverlay.EnsureCreated();
                win?.Open();
            }
            catch (Exception e)
            {
                Plugin.LogError("toggle mini ticker failed", e);
            }
        }

        internal static void OpenMiniTickerForStar(StarData star)
        {
            try
            {
                if (star != null && GameMain.galaxy != null)
                {
                    ExchangeState.PrefPinnedStarIndex = star.index;
                    ExchangeState.PrefPinnedStarSeed = star.seed;
                    ExchangeState.PrefPinnedGalaxySeed = GameMain.galaxy.seed;
                    ExchangeState.SaveGlobalPrefs();
                }
                if (!CanCreateWindows()) return;
                MiniTickerOverlay win = MiniTickerOverlay.EnsureCreated();
                if (win == null) return;
                if (!win.active) win.Open();
                win.ForceRefresh();
            }
            catch (Exception e)
            {
                Plugin.LogError("open mini ticker for star failed", e);
            }
        }

        /// <summary>S-H2：新档 / 读档前关闭全部浮窗并复位静态市场状态，避免跨档串档。</summary>
        internal static void OnGameReset()
        {
            try
            {
                ExchangeState.ResetAll();
                StockTerminalWindow.CloseAndInvalidate();
                MiniTickerOverlay.CloseAndInvalidate();
                ExchangeInspectorWindow.ResetSnapshot();
            }
            catch (Exception e)
            {
                Plugin.LogError("ui game reset failed", e);
            }
        }

        internal static void Shutdown()
        {
            try
            {
                StockTerminalWindow.DestroyInstance();
                MiniTickerOverlay.DestroyInstance();
                ExchangeInspectorWindow.DestroyStatic();
            }
            catch (Exception e)
            {
                Plugin.LogError("ui shutdown failed", e);
            }
        }

        internal static bool CanCreateWindows()
        {
            if (DSPGame.IsMenuDemo || !GameMain.isRunning || GameMain.data == null)
            {
                return false;
            }
            UIRoot root = UIRoot.instance;
            if (root == null) return false;
            UIGame ui = root.uiGame;
            if (ui == null || ui.inserterWindow == null || ui.tankWindow == null || ui.assemblerWindow == null)
            {
                return false;
            }
            return true;
        }

        internal static void GetParentSize(RectTransform parent, out float width, out float height)
        {
            width = parent != null ? parent.rect.width : 1920f;
            height = parent != null ? parent.rect.height : 1080f;
            if (width <= 1f) width = 1920f;
            if (height <= 1f) height = 1080f;
        }

        /// <summary>视口安全钳位：确保窗口在 1280×720 及 150% UI 缩放下不飞出屏幕。</summary>
        internal static void ClampAndPlaceWindow(RectTransform root, float winW, float winH, float desiredLeft, float desiredTop)
        {
            if (root == null) return;
            RectTransform parent = root.parent as RectTransform;
            GetParentSize(parent, out float pw, out float ph);
            float left = desiredLeft;
            float top = desiredTop;
            const float margin = 8f;
            if (left + winW > pw - margin) left = (pw - winW) * 0.5f;
            if (top + winH > ph - margin) top = (ph - winH) * 0.5f;
            if (left < margin) left = margin;
            if (top < margin) top = margin;
            root.anchoredPosition = new Vector2(
                -pw * 0.5f + winW * 0.5f + left,
                ph * 0.5f - winH * 0.5f - top);
        }

        internal static void ToggleNavigation(StarData star)
        {
            try
            {
                Player player = GameMain.mainPlayer;
                if (player == null || player.navigation == null || star == null) return;
                int astroId = star.astroId;
                if (astroId <= 0) return;
                player.navigation.indicatorAstroId = player.navigation.indicatorAstroId == astroId ? 0 : astroId;
            }
            catch (Exception e)
            {
                Plugin.LogError("toggle navigation failed", e);
            }
        }

        internal static double DistanceLy(StarData from, StarData to)
        {
            if (from == null || to == null || from == to) return 0.0;
            double dx = to.uPosition.x - from.uPosition.x;
            double dy = to.uPosition.y - from.uPosition.y;
            double dz = to.uPosition.z - from.uPosition.z;
            double meters = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            // DSP 1 ly = 2400000 * 10 = 2.4e7 m（参考原版 StarData.uPosition，60 AU/ly * 40000 m/AU）
            return meters / 2400000.0;
        }

        internal static string StarDisplayName(StarData star, int maxLen = 14)
        {
            if (star == null) return "?";
            string name = star.displayName;
            if (string.IsNullOrEmpty(name)) name = star.name;
            if (string.IsNullOrEmpty(name)) return "#" + star.index;
            return name.Length <= maxLen ? name : name.Substring(0, maxLen);
        }

        internal static string FormatCountdown(double seconds)
        {
            if (seconds < 0) seconds = 0;
            int total = (int)Math.Ceiling(seconds);
            int m = total / 60;
            int s = total % 60;
            return $"{m:00}:{s:00}";
        }

        internal static string FormatCount(long v)
        {
            if (Math.Abs(v) >= 1000000) return (v / 1000000.0).ToString("0.00") + "M";
            if (Math.Abs(v) >= 10000) return (v / 1000.0).ToString("0.0") + "k";
            return v.ToString("N0");
        }

        internal static void SetText(Text target, string value)
        {
            if (target != null && !string.Equals(target.text, value, StringComparison.Ordinal))
            {
                target.text = value;
            }
        }

        internal static long Mix(long h, long v)
        {
            unchecked
            {
                h ^= v + unchecked((long)0x9e3779b97f4a7c15UL) + (h << 6) + (h >> 2);
                return h;
            }
        }

        internal static StarData ResolvePinnedOrLocalStar()
        {
            var galaxy = GameMain.galaxy;
            if (galaxy != null && galaxy.stars != null &&
                ExchangeState.PrefPinnedGalaxySeed == galaxy.seed &&
                ExchangeState.PrefPinnedStarIndex >= 0 &&
                ExchangeState.PrefPinnedStarIndex < galaxy.starCount)
            {
                var candidate = galaxy.stars[ExchangeState.PrefPinnedStarIndex];
                if (candidate != null && candidate.seed == ExchangeState.PrefPinnedStarSeed)
                {
                    return candidate;
                }
            }
            return GameMain.localStar;
        }
    }
}
