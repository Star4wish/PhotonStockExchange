using System;
using System.Reflection;
using BepInEx;
using DSPCore;
using HarmonyLib;
using UnityEngine;

namespace StockExchange
{
    /// <summary>
    /// 光子证券交易所：DSPCore 0.3.0 原生入口（v0.3.0）。
    ///
    /// 全部生命周期、原型声明、实体组件、蓝图复制、共享悬浮球、建筑检视窗口绑定与双轴导航终端均接入 DSPCore 0.3.0。
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, Version)]
    [BepInDependency(DSPCorePlugin.PluginGuid)]
    [BepInProcess("DSPGAME.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.xcm.dsp.stockexchange";
        public const string PluginName = "Photon Stock Exchange";
        public const string Version = "0.3.0";

        public const string GUID = PluginGuid;
        public const string NAME = PluginName;
        public const string VERSION = Version;

        // ===== 首选原型 ID（运行时始终读取 RuntimeCoinId / RuntimeExchangeId / RuntimeRecipeId） =====
        public const int ItemCoin = 6008;
        public const int ItemExchange = 6009;
        public const int RecipeExchange = 6010;
        public const int RecipeGridIndexExchange = 2314;
        public const int ModelExchange = 1089;
        public const int BuildIndexExchange = 410;

        // ===== 复用原版 =====
        public const int VanillaItemFractionator = 2314;
        public const int VanillaModelFractionator = 119;
        public const int ItemSunSail = 1501;
        public const int ItemSmallRocket = 1503;
        public const int ItemCriticalPhoton = 1208;

        private const string CoinIconResource = "StockExchange.coin.png";
        private const string CoinIconLogicalPath = "Icons/ItemRecipe/energy-coin";
        private const string FractionatorIconPath = "Icons/ItemRecipe/fractionator";

        private const int KeyConflictMask = KeyConflictMovement | KeyConflictFlying | KeyConflictSailing |
            KeyConflictBuildMode1 | KeyConflictKeyboard;
        private const int KeyConflictMovement = 1;
        private const int KeyConflictBuildMode1 = 4;
        private const int KeyConflictFlying = 256;
        private const int KeyConflictSailing = 512;
        private const int KeyConflictKeyboard = 2048;

        public static Plugin Instance { get; private set; }
        public static bool Registered { get; private set; }

        internal static ModContext Mod;
        internal static Harmony Harmony;

        internal static ItemProto CoinItem;
        internal static ItemProto ExchangeItem;
        internal static RecipeProto ExchangeRecipe;
        internal static TabSlot MarketTab;

        // S-C3：运行时动态解析 ID，兼容任何其它 MOD 先占 6008..6010 触发的重映射
        internal static int RuntimeCoinId => CoinItem != null && CoinItem.ID > 0 ? CoinItem.ID : ItemCoin;
        internal static int RuntimeExchangeId => ExchangeItem != null && ExchangeItem.ID > 0 ? ExchangeItem.ID : ItemExchange;
        internal static int RuntimeRecipeId => ExchangeRecipe != null && ExchangeRecipe.ID > 0 ? ExchangeRecipe.ID : RecipeExchange;

        // DSPCore Options
        public static OptionEntry<double> TaxRate;
        public static OptionEntry<double> BasePrice;
        public static OptionEntry<double> RegionSpread;
        public static OptionEntry<double> Volatility;
        public static OptionEntry<int> PricePeriodMinutes;
        public static OptionEntry<int> PhotonCoinCost;
        public static OptionEntry<bool> EnableMarketImpact;
        public static OptionEntry<bool> EnableDysonPhotonDiscount;
        public static OptionEntry<int> UnlockTechId;
        public static OptionEntry<bool> EnableTint;
        public static OptionEntry<bool> VerboseLog;
        public static OptionEntry<bool> RequirePower;

        private static Texture2D _goldIconTexture;
        private static Sprite _goldIconSprite;
        private static Texture2D _coinIconTexture;
        private static Sprite _coinIconSprite;
        private static int _errorLogged;
        private static bool _cleanedUp;

        private void Awake()
        {
            Instance = this;
            try
            {
                Mod = DspCore.Bind(this);
                Mod.SetDisplayName(StockExchangeLocalization.TitleKey);
                StockExchangeLocalization.Register(Mod);
                RegisterOptions();
                Mod.SetCompetitiveUploadBlocked();
                RegisterMarketTab();

                Mod.Data(RegisterProtos);
                Mod.DataPostLoad(_ => ApplyClientPresentation());

                // 实体组件与蓝图复制（DSPCore 0.3.0 原生机制）
                Mod.RegisterComponentForItem<ExchangeComponent>("exchange-comp", "exchange");
                Mod.RegisterBlueprint("trade-config", CopyBlueprintData, ApplyBlueprintData, o =>
                {
                    o.CanPaste = CanPasteBlueprintData;
                    o.ApplyPrebuild = ApplyBlueprintData;
                });

                // 存档数据 & 跨档偏好
                ExchangeState.RegisterSaveAndPrefs(Mod);

                // 可选生产过程提供器（量化计算器 MOD 读取）
                Mod.RegisterProductionProvider(new ExchangeProductionProvider());

                // 建筑检视窗口绑定（S-H1）
                Mod.BindBuildingWindow<ExchangeInspectorWindow>("exchange", ExchangeInspectorWindow.BindBuilding);

                // 快捷键与共享 MOD 悬浮球入口
                RegisterKeyBinds();
                RegisterHudEntries();

                // Harmony 补丁
                Harmony = new Harmony(PluginGuid);
                Patches.Register(Mod, Harmony);

                // 生命周期钩子（S-H2 / 状态复位）
                Lifecycle.OnBeforeLoad(_ => UiRuntime.OnGameReset());
                Lifecycle.OnNewGame(UiRuntime.OnGameReset);
                Lifecycle.OnAfterLoad(ExchangeLogic.EnsureRecipeUnlocked);
                Lifecycle.OnNewGame(ExchangeLogic.EnsureRecipeUnlocked);
                Lifecycle.OnDestroyed(Cleanup);

                Logger.LogInfo($"{NAME} v{VERSION} bound to DSPCore {DspCore.Version}");
            }
            catch (Exception e)
            {
                LogError("DSPCore initialization failed", e);
            }
        }

        private void OnDestroy()
        {
            Cleanup();
        }

        private static void RegisterOptions()
        {
            var economy = Mod.OptionsSection("Economy").ShowInSettings();
            TaxRate = economy.BindDoubleRange("TaxRate", 0.02, (0.0, 0.2),
                "买卖印花税比例（0~0.2）。买入需要多付、卖出会少得。", step: 0.005);
            BasePrice = economy.BindDoubleRange("BasePrice", 1.00, (0.2, 5.0),
                "全局基准价：1 能量币值多少太阳帆（未计地区与涨跌）；最终价格限制在 0.2~5。", step: 0.05);
            RegionSpread = economy.BindDoubleRange("RegionSpread", 0.30, (0.0, 1.0),
                "星系间地区价差幅度：0.3 表示各星系价格在 0.7~1.3 倍之间浮动。", step: 0.05);
            Volatility = economy.BindDoubleRange("Volatility", 0.15, (0.0, 1.0),
                "时间涨跌幅度：0.15 表示价格每期在 ±15% 内波动。", step: 0.05);
            PricePeriodMinutes = economy.BindIntRange("PricePeriodMinutes", 10, (1, 1440),
                "价格刷新周期（分钟）。默认 10 分钟。");
            PhotonCoinCost = economy.BindIntRange("PhotonCoinCost", 10, (1, 1000),
                "买入 1 枚临界光子所需能量币（硬核=20 / 平衡=10 / 爽玩=1）。");
            EnableMarketImpact = economy.BindBool("EnableMarketImpact", true,
                "启用星系供需滑点：大量买币推高本地币价、大量卖币压低币价，每期向基准价衰减 30%。");
            EnableDysonPhotonDiscount = economy.BindBool("EnableDysonPhotonDiscount", true,
                "启用戴森球光子折扣：本星系戴森球/太阳帆发电量越高，光子兑换折扣越大（最高减免 30%）。");
            RequirePower = economy.BindBool("RequirePower", true,
                "交易所是否必须通电才工作（与原版建筑一致）。");

            var unlock = Mod.OptionsSection("Unlock").ShowInSettings();
            UnlockTechId = unlock.BindInt("UnlockTechId", 1508,
                "解锁本建筑配方的科技 ID。1508 = 任务完成！(通关科技)；填 0 表示开局即可用。");

            var visual = Mod.OptionsSection("Visual").ShowInSettings();
            EnableTint = visual.BindBool("EnableTint", true,
                "把交易所建筑染成金色，便于与木色分馏塔区分。");

            var debug = Mod.OptionsSection("Debug").ShowInSettings();
            VerboseLog = debug.BindBool("VerboseLog", false,
                "输出交易明细日志。");
        }

        private static void RegisterKeyBinds()
        {
            Mod.BindKey("open-terminal", StockExchangeLocalization.KeyTerminalName, "Alt+Alpha3",
                UiRuntime.ToggleTerminalWindow, o =>
                {
                    o.Action = CoreKeyAction.Press;
                    o.ConflictGroup = KeyConflictMask;
                    o.CanOverride = true;
                });
            Mod.BindKey("open-ticker", StockExchangeLocalization.KeyTickerName, "Alt+Alpha4",
                UiRuntime.ToggleMiniTicker, o =>
                {
                    o.Action = CoreKeyAction.Press;
                    o.ConflictGroup = KeyConflictMask;
                    o.CanOverride = true;
                });
        }

        private static void RegisterHudEntries()
        {
            Mod.AddHudEntry("terminal", StockExchangeLocalization.HudTerminalName, UiRuntime.ToggleTerminalWindow, o =>
            {
                o.IconPath = CoinIconLogicalPath;
                o.Order = 10;
                o.VisibleWhen = () => !DSPGame.IsMenuDemo && GameMain.isRunning;
            });
            Mod.AddHudEntry("ticker", StockExchangeLocalization.HudTickerName, UiRuntime.ToggleMiniTicker, o =>
            {
                o.IconPath = FractionatorIconPath;
                o.Order = 11;
                o.VisibleWhen = () => !DSPGame.IsMenuDemo && GameMain.isRunning;
            });
        }

        private static void RegisterMarketTab()
        {
            MarketTab = DspCoreCompat.RegisterTab(Mod, "market", StockExchangeLocalization.MarketTabNameKey, FractionatorIconPath);
        }

        private static void RegisterProtos(ProtoPhaseContext data)
        {
            // 能量币：DSPCore 0.3.0 不再调用 .Build()，隐式转换/取 .Proto
            CoinItem = data.CreateItem(
                    new ProtoStableId("energy-coin", ItemCoin),
                    EItemType.Material,
                    stackSize: 500,
                    iconPath: FractionatorIconPath,
                    iconTag: "coin",
                    gridIndex: DspCoreCompat.GridIndex(MarketTab, 1, 1))
                .Name(StockExchangeLocalization.CoinNameKey)
                .Description(StockExchangeLocalization.CoinDescriptionKey)
                .CargoColors(new Color(1.00f, 0.85f, 0.20f), new Color(0.95f, 0.62f, 0.10f))
                .UnlockAlways();

            // 交易所建筑：深克隆原版分馏塔
            ExchangeItem = data.CloneBuilding(
                    new ProtoStableId("exchange", ItemExchange),
                    VanillaItemFractionator,
                    ModelExchange)
                .Name(StockExchangeLocalization.ExchangeNameKey)
                .Description(StockExchangeLocalization.ExchangeDescriptionKey)
                .Type(EItemType.Production)
                .StackSize(20)
                .Grid(MarketTab, 1, 2)
                .BuildBar(category: 4, row: 1, index: 10)
                .Icon(FractionatorIconPath)
                .UnlockByRecipe()
                .ConfigurePrefab(prefab =>
                {
                    prefab.fracFluidInputMax = 0;
                    prefab.fracProductOutputMax = 0;
                    prefab.fracFluidOutputMax = 0;
                })
                .Configure(item =>
                {
                    item.IconTag = "exchange";
                    item.BuildIndex = BuildIndexExchange;
                });

            // ⚠️ 双版本兼容：新版 CreateRecipe 第 3 参数单位为【秒】；R2 由兼容层换算为 tick。
            var recipeBuilder = DspCoreCompat.CreateRecipe(
                    data,
                    new ProtoStableId("exchange-recipe", RecipeExchange),
                    ERecipeType.Assemble,
                    3.0,
                    new[]
                    {
                        new ItemAmount(1103, 8), // 钢材
                        new ItemAmount(1108, 4), // 石材
                        new ItemAmount(1110, 4), // 玻璃
                        new ItemAmount(1303, 1), // 处理器
                    },
                    new[]
                    {
                        new ItemAmount("exchange", 1),
                    })
                .Name(StockExchangeLocalization.ExchangeNameKey)
                .TimeSpend(180)
                .Icon(FractionatorIconPath)
                .Handcraft(false)
                .Configure(proto =>
                {
                    proto.GridIndex = RecipeGridIndexExchange; // 2314
                    proto.Description = StockExchangeLocalization.RecipeDescriptionKey;
                });

            int techId = UnlockTechId.Value;
            if (techId > 0)
            {
                recipeBuilder.UnlockByTech(techId);
            }
            ExchangeRecipe = recipeBuilder;
            Registered = true;

            LogAlways($"[DSPCore/StockExchange] v{VERSION} registered: coin={RuntimeCoinId}, building={RuntimeExchangeId}, recipe={RuntimeRecipeId}, model={ExchangeItem.ModelIndex}");
        }

        private static int[] CopyBlueprintData(PlanetFactory factory, int objectId)
        {
            if (factory == null || factory.entityPool == null || objectId <= 0 || objectId >= factory.entityPool.Length)
            {
                return null;
            }
            ref EntityData ent = ref factory.entityPool[objectId];
            if (ent.protoId != RuntimeExchangeId)
            {
                return null;
            }
            int mode = (int)TradeMode.BuySails;
            var fs = factory.factorySystem;
            if (fs != null && ent.fractionatorId > 0 && fs.fractionatorPool != null && ent.fractionatorId < fs.fractionatorPool.Length)
            {
                mode = ExchangeLogic.GetMode(in fs.fractionatorPool[ent.fractionatorId]);
            }
            var comp = ExchangeLogic.GetOrNullComponent(factory, objectId);
            return comp != null ? comp.ToBlueprintData(mode) : new[] { mode, 0, ExchangeComponent.DefaultLimitPriceMilli, 0 };
        }

        private static bool CanPasteBlueprintData(PlanetFactory factory, int entityId, int[] data)
        {
            if (factory == null || factory.entityPool == null || entityId <= 0 || entityId >= factory.entityPool.Length)
            {
                return false;
            }
            return factory.entityPool[entityId].protoId == RuntimeExchangeId &&
                   ExchangeComponent.IsValidBlueprintData(data);
        }

        private static void ApplyBlueprintData(PlanetFactory factory, int entityId, int[] data)
        {
            ExchangeLogic.ApplyBlueprintConfig(factory, entityId, data);
        }

        private static void ApplyClientPresentation()
        {
            try
            {
                var model = ExchangeItem != null && ExchangeItem.ModelIndex > 0 ? LDB.models.Select(ExchangeItem.ModelIndex) : null;
                var src = LDB.models.Select(VanillaModelFractionator);
                if (model != null && model.prefabDesc != null && src != null && src.prefabDesc != null)
                {
                    model.HpMax = src.HpMax;
                    model.prefabDesc.workEnergyPerTick = src.prefabDesc.workEnergyPerTick;
                    model.prefabDesc.idleEnergyPerTick = src.prefabDesc.idleEnergyPerTick;
                    model.prefabDesc.fracFluidInputMax = 0;
                    model.prefabDesc.fracProductOutputMax = 0;
                    model.prefabDesc.fracFluidOutputMax = 0;

                    if (EnableTint != null && EnableTint.Value)
                    {
                        TintModel(model, new Color(1.00f, 0.78f, 0.25f));
                    }
                }

                TryApplyEmbeddedCoinIcon();
                TryApplyGoldFractionatorIcon();
            }
            catch (Exception e)
            {
                LogError("DataPostLoad presentation failed", e);
            }
        }

        private static void TintModel(ModelProto model, Color color)
        {
            var desc = model.prefabDesc;
            if (desc == null) return;

            if (desc.lodMaterials != null)
            {
                for (int lod = 0; lod < desc.lodMaterials.Length; lod++)
                {
                    var mats = desc.lodMaterials[lod];
                    if (mats == null) continue;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (i != 0 || mats[i] == null) continue;
                        desc.lodMaterials[lod][i] = new Material(mats[i]) { color = color };
                    }
                }
            }

            if (desc.materials != null && desc.materials.Length > 0 && desc.materials[0] != null)
            {
                desc.materials[0] = new Material(desc.materials[0]) { color = color };
            }
        }

        /// <summary>S-H4：生成金色分馏塔图标（含不可读纹理 RenderTexture 回退），同步至物品与配方。</summary>
        private static void TryApplyGoldFractionatorIcon()
        {
            try
            {
                var srcItem = LDB.items.Select(VanillaItemFractionator);
                var sp = srcItem != null ? srcItem.iconSprite : null;
                if (sp == null || sp.texture == null)
                {
                    Instance?.Logger.LogWarning("[icon] vanilla fractionator sprite missing");
                    return;
                }

                Texture2D readableTex = null;
                bool tempCreated = false;
                var srcTex = sp.texture;
                Rect r = sp.rect;
                int x = (int)r.x;
                int y = (int)r.y;
                int w = Math.Max(1, (int)r.width);
                int h = Math.Max(1, (int)r.height);

                if (srcTex.isReadable)
                {
                    readableTex = srcTex;
                }
                else
                {
                    RenderTexture rt = RenderTexture.GetTemporary(srcTex.width, srcTex.height, 0, RenderTextureFormat.ARGB32);
                    RenderTexture prev = RenderTexture.active;
                    try
                    {
                        Graphics.Blit(srcTex, rt);
                        RenderTexture.active = rt;
                        readableTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                        readableTex.ReadPixels(new Rect(x, srcTex.height - y - h, w, h), 0, 0);
                        readableTex.Apply();
                        x = 0;
                        y = 0;
                        tempCreated = true;
                    }
                    finally
                    {
                        RenderTexture.active = prev;
                        RenderTexture.ReleaseTemporary(rt);
                    }
                }

                var pixels = readableTex.GetPixels(x, y, w, h);
                if (tempCreated)
                {
                    UnityEngine.Object.Destroy(readableTex);
                }

                for (int i = 0; i < pixels.Length; i++)
                {
                    var p = pixels[i];
                    float lum = p.r > p.g ? (p.r > p.b ? p.r : p.b) : (p.g > p.b ? p.g : p.b);
                    lum = Math.Min(1f, lum * 1.12f);
                    p.r = lum;
                    p.g = lum * 0.78f;
                    p.b = lum * 0.24f;
                    pixels[i] = p;
                }

                ReleaseGoldIcon();
                _goldIconTexture = new Texture2D(w, h, TextureFormat.RGBA32, false);
                _goldIconTexture.SetPixels(pixels);
                _goldIconTexture.Apply();
                _goldIconSprite = Sprite.Create(_goldIconTexture, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f);

                if (ExchangeItem != null)
                {
                    SetIconSprite(ExchangeItem, "_iconSprite", _goldIconSprite);
                }
                if (ExchangeRecipe != null)
                {
                    SetIconSprite(ExchangeRecipe, "_iconSprite", _goldIconSprite);
                }
                LogAlways($"[icon] gold fractionator icon applied to item & recipe: {w}x{h} (rtFallback={tempCreated})");
            }
            catch (Exception e)
            {
                LogError("fractionator icon tint failed", e);
            }
        }

        /// <summary>从内嵌 PNG 加载能量币图标并应用至物品原型（DSPCore 0.3.0 中 IconFromEmbedded 为 internal）。</summary>
        private static void TryApplyEmbeddedCoinIcon()
        {
            try
            {
                if (CoinItem == null) return;
                using var stream = typeof(Plugin).Assembly.GetManifestResourceStream(CoinIconResource);
                if (stream == null)
                {
                    Instance?.Logger.LogWarning("[icon] embedded resource missing: " + CoinIconResource);
                    return;
                }
                var bytes = new byte[stream.Length];
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int read = stream.Read(bytes, offset, bytes.Length - offset);
                    if (read <= 0) break;
                    offset += read;
                }
                ReleaseCoinIcon();
                _coinIconTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(_coinIconTexture, bytes))
                {
                    ReleaseCoinIcon();
                    return;
                }
                _coinIconSprite = Sprite.Create(
                    _coinIconTexture,
                    new Rect(0f, 0f, _coinIconTexture.width, _coinIconTexture.height),
                    new Vector2(0.5f, 0.5f),
                    100f);
                SetIconSprite(CoinItem, "_iconSprite", _coinIconSprite);
            }
            catch (Exception e)
            {
                LogError("embedded coin icon load failed", e);
            }
        }

        private static void ReleaseCoinIcon()
        {
            if (_coinIconSprite != null)
            {
                UnityEngine.Object.Destroy(_coinIconSprite);
                _coinIconSprite = null;
            }
            if (_coinIconTexture != null)
            {
                UnityEngine.Object.Destroy(_coinIconTexture);
                _coinIconTexture = null;
            }
        }

        private static void ReleaseGoldIcon()
        {
            if (_goldIconSprite != null)
            {
                UnityEngine.Object.Destroy(_goldIconSprite);
                _goldIconSprite = null;
            }
            if (_goldIconTexture != null)
            {
                UnityEngine.Object.Destroy(_goldIconTexture);
                _goldIconTexture = null;
            }
        }

        private static void SetIconSprite(object proto, string fieldName, Sprite sprite)
        {
            if (proto == null || sprite == null) return;
            var field = proto.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            field?.SetValue(proto, sprite);
        }

        private static void Cleanup()
        {
            if (_cleanedUp) return;
            _cleanedUp = true;
            try
            {
                UiRuntime.Shutdown();
                ReleaseCoinIcon();
                ReleaseGoldIcon();
                if (Harmony != null)
                {
                    Harmony.UnpatchSelf();
                    Harmony = null;
                }
            }
            catch (Exception e)
            {
                LogError("DSPCore cleanup failed", e);
            }
        }

        internal static void LogError(string what, Exception e)
        {
            if (_errorLogged++ > 20) return;
            Instance?.Logger.LogError($"{what}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
        }

        internal static void LogInfo(string msg)
        {
            if (VerboseLog != null && VerboseLog.Value)
            {
                Instance?.Logger.LogInfo(msg);
            }
        }

        internal static void LogAlways(string msg)
        {
            Instance?.Logger.LogInfo(msg);
        }
    }
}
