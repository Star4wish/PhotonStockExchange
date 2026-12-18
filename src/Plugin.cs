using System;
using System.Reflection;
using BepInEx;
using DSPCore;
using HarmonyLib;
using UnityEngine;

namespace StockExchange
{
    /// <summary>
    /// 星际能量币交易所：DSPCore 0.2.0 原生入口。
    ///
    /// 生命周期全部由 DSPCore 驱动：DspCore.Bind → OptionsSection 配置 → Text 本地化
    /// → Data/DataPostLoad 原型与表现 → KeyBind 回调 → Lifecycle.OnUpdate 输入轮询。
    /// 界面全部是 DSPCore 通用 UI（UiWindow 子类，见 MarketWindow / ChartWindow / ExchangeWindow），
    /// 不再有 IMGUI 自绘组件；交易所传送带上的状态机与游戏级 Harmony 补丁属于本模组业务，保留在独立文件中。
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, Version)]
    [BepInDependency(DSPCorePlugin.PluginGuid)]
    [BepInProcess("DSPGAME.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.xcm.dsp.stockexchange";
        public const string PluginName = "Photon Stock Exchange";
        public const string Version = "0.2.1";

        // 保留旧公开常量名，方便外部诊断脚本按原标识查询。
        public const string GUID = PluginGuid;
        public const string NAME = PluginName;
        public const string VERSION = Version;

        // ===== 本 MOD 原型 ID（稳定键由 DSPCore 持久化；这里保留既有首选编号便于配装识别） =====
        // 建筑类物品 ID 必须 < 32768 —— EntityData.protoId 是 short。
        public const int ItemCoin = 6008;           // 能量币
        public const int ItemExchange = 6009;       // 能量币交易所（建筑）
        public const int RecipeExchange = 6010;     // 建筑配方
        // 配方在配方选择器「建筑页」的格位：page 2 / row 3 / col 14 = 2*1000 + 3*100 + 14 = 2314。
        // GridIndexes.From(tab,row,index) 使用同一编码；2314 位于原版建筑配方 2301–2313 之后。
        public const int RecipeGridIndexExchange = 2314;
        // 首选模型编号：旧版 667 已被游戏/其他内容占用，DSPCore 在干净基线安全分配 1089。
        // 这是首选提示而非硬编码保证；运行时始终读取 ExchangeItem.ModelIndex。
        public const int ModelExchange = 1089;
        // 建造菜单：仓储页（category=4）第 1 行第 10 格 = BuildIndex 410。
        public const int BuildIndexExchange = 410;

        // ===== 复用原版 =====
        public const int VanillaItemFractionator = 2314;
        public const int VanillaModelFractionator = 119;
        public const int ItemSunSail = 1501;
        public const int ItemSmallRocket = 1503;
        public const int ItemCriticalPhoton = 1208;

        private const string CoinIconResource = "StockExchange.coin.png";
        // DSPCore 的冲突组是整数掩码。沿用旧版选择的游戏动作组：移动/飞行/航行/建造模式一/键盘键位。
        private const int KeyConflictMask = KeyConflictMovement | KeyConflictFlying | KeyConflictSailing |
            KeyConflictBuildMode1 | KeyConflictKeyboard;
        private const int KeyConflictMovement = 1;
        private const int KeyConflictBuildMode1 = 4;
        private const int KeyConflictFlying = 256;
        private const int KeyConflictSailing = 512;
        private const int KeyConflictKeyboard = 2048;

        public static Plugin Instance { get; private set; }
        public static bool Registered { get; private set; }

        // DSPCore 的模组上下文与按条件装配的 Harmony 入口。
        internal static ModContext Mod;
        internal static Harmony Harmony;

        internal static ItemProto CoinItem;
        internal static ItemProto ExchangeItem;
        internal static RecipeProto ExchangeRecipe;
        internal static TabSlot MarketTab;

        // DSPCore Options：强类型、独立 cfg，并出现在原版「模组设置」页。
        public static OptionEntry<double> TaxRate;
        public static OptionEntry<double> BasePrice;
        public static OptionEntry<double> RegionSpread;
        public static OptionEntry<double> Volatility;
        public static OptionEntry<int> PricePeriodMinutes;
        public static OptionEntry<int> PhotonCoinCost;
        public static OptionEntry<int> UnlockTechId;
        public static OptionEntry<bool> EnableTint;
        public static OptionEntry<bool> VerboseLog;
        public static OptionEntry<bool> RequirePower;

        private static int errorLogged;
        private static bool cleanedUp;

        private void Awake()
        {
            Instance = this;
            try
            {
                Mod = DspCore.Bind(this);
                Mod.SetDisplayName(StockExchangeLocalization.TitleKey);
                StockExchangeLocalization.Register(Mod);
                RegisterOptions();
                Mod.BlockCompetitiveUpload();
                RegisterMarketTab();

                Mod.Data(data => RegisterProtos(data));
                Mod.DataPostLoad(data => ApplyClientPresentation());

                RegisterKeyBinds();
                Harmony = new Harmony(PluginGuid);
                Patches.Register(Harmony);

                Lifecycle.OnUpdate(UiRuntime.UpdateRuntime);
                Lifecycle.OnDestroyed(Cleanup);
                Logger.LogInfo($"{NAME} v{VERSION} bound to DSPCore {DspCore.Version} (coin={ItemCoin}, building={ItemExchange})");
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
            var economy = Mod.OptionsSection("Economy").ForSettingsPage();
            TaxRate = economy.BindDoubleRange("TaxRate", 0.02,
                "买卖印花税比例（0~0.2）。买入需要多付、卖出会少得。", 0.0, 0.2, ui: null, step: 0.005);
            BasePrice = economy.BindDoubleRange("BasePrice", 1.00,
                "全局基准价：1 能量币值多少太阳帆（未计地区与涨跌）；最终价格仍限制在 0.2~5。", 0.2, 5.0, ui: null, step: 0.05);
            RegionSpread = economy.BindDoubleRange("RegionSpread", 0.30,
                "星系间地区价差幅度：0.3 表示各星系价格在 0.7~1.3 倍之间浮动。", 0.0, 1.0, ui: null, step: 0.05);
            Volatility = economy.BindDoubleRange("Volatility", 0.15,
                "时间涨跌幅度：0.15 表示价格每期在 ±15% 内波动。", 0.0, 1.0, ui: null, step: 0.05);
            PricePeriodMinutes = economy.BindIntRange("PricePeriodMinutes", 10,
                "价格刷新周期（分钟）。默认 10 分钟。", 1, 1440);
            PhotonCoinCost = economy.BindIntRange("PhotonCoinCost", 1,
                "买入 1 枚临界光子需要多少能量币。默认 1 币 = 1 光子。", 1, 1000);
            RequirePower = economy.BindBool("RequirePower", true,
                "交易所是否必须通电才工作（与原版建筑一致）。");

            var unlock = Mod.OptionsSection("Unlock").ForSettingsPage();
            UnlockTechId = unlock.BindInt("UnlockTechId", 1508,
                "解锁本建筑配方的科技 ID。1508 = 任务完成！(通关科技)；填 0 表示开局即可用。");

            var visual = Mod.OptionsSection("Visual").ForSettingsPage();
            EnableTint = visual.BindBool("EnableTint", true,
                "把交易所建筑染成金色，便于与木色分馏塔区分。");

            var debug = Mod.OptionsSection("Debug").ForSettingsPage();
            VerboseLog = debug.BindBool("VerboseLog", false,
                "输出交易明细日志。");
        }

        private static void RegisterKeyBinds()
        {
            // DSPCore 负责把按键注入原版按键页、保存覆盖，并在按键按下时调用这里。
            Mod.KeyBind("open-market", StockExchangeLocalization.KeyMarketName, "Alt+Alpha3",
                UiRuntime.ToggleMarketPanel, CoreKeyAction.Press, KeyConflictMask, canOverride: true);
            Mod.KeyBind("open-chart", StockExchangeLocalization.KeyChartName, "Alt+Alpha4",
                UiRuntime.ToggleChartPanel, CoreKeyAction.Press, KeyConflictMask, canOverride: true);
        }

        /// <summary>DSPCore 原生自定义分页：能量币与交易所物品共用一个声明过的分页槽位，由 DSPCore 投影到各物品界面。</summary>
        private static void RegisterMarketTab()
        {
            const string tabIconId = "stockexchange.icon.tab.market";
            global::DSPCore.Icons.FromEmbedded(tabIconId, Mod.Guid, typeof(Plugin).Assembly, CoinIconResource);
            MarketTab = Mod.AddTab("market", StockExchangeLocalization.MarketTabNameKey, tabIconId, order: 0);
        }

        /// <summary>
        /// DSPCore Data 阶段：使用稳定键声明能量币、交易所建筑、模型克隆与配方。
        /// </summary>
        private static void RegisterProtos(ProtoPhaseContext data)
        {
            // 能量币：成品材料，堆叠 500；PNG 直接交给 DSPCore 内嵌图标管线。
            CoinItem = data.CreateItem("energy-coin", StockExchangeLocalization.CoinNameKey, ItemCoin)
                .Description(StockExchangeLocalization.CoinDescriptionKey)
                .Type(EItemType.Material)
                .StackSize(500)
                .Grid(MarketTab, 1, 1)
                .CargoColors(new Color(1.00f, 0.85f, 0.20f), new Color(0.95f, 0.62f, 0.10f))
                .IconFromEmbedded(typeof(Plugin).Assembly, CoinIconResource)
                .UnlockAlways()
                .Configure(item => item.IconTag = "coin")
                .Build();

            // 交易所建筑：深克隆原版分馏塔物品、模型和预制体；首选模型 1089、物品 6009。
            ExchangeItem = data.CloneBuilding("exchange", VanillaItemFractionator,
                    StockExchangeLocalization.ExchangeNameKey, ItemExchange, ModelExchange)
                .Description(StockExchangeLocalization.ExchangeDescriptionKey)
                .Type(EItemType.Production)
                .StackSize(20)
                .Grid(MarketTab, 1, 2)
                .BuildBar(category: 4, row: 1, index: 10) // BuildIndex 410，仓储页第 10 格
                .UnlockByRecipe()
                .ConfigurePrefab(prefab =>
                {
                    // 原版分馏逻辑关闭；传送带兑现在 ExchangeLogic 中完成。
                    prefab.fracFluidInputMax = 0;
                    prefab.fracProductOutputMax = 0;
                    prefab.fracFluidOutputMax = 0;
                })
                .Configure(item =>
                {
                    item.IconTag = "exchange";
                    item.BuildIndex = BuildIndexExchange;
                })
                .Build();

            // 构建器 .Icon(...) 会把路径解析为模组资源根；原版 Resources 图标直接经 Icons.BindToProto 保留原始路径。
            // DSPCore 在派生缓存重建时应用此 Sprite，并在 DataPostLoad 前为无图标配方自动继承产物图标。
            global::DSPCore.Icons.BindToProto(
                id: "stockexchange.icon.item.exchange",
                ownerModGuid: Mod.Guid,
                assetPath: "Icons/ItemRecipe/fractionator",
                targetKind: ProtoKind.Item,
                targetProtoId: ExchangeItem.ID);

            var recipe = data.CreateRecipe("exchange-recipe", ERecipeType.Assemble, 180,
                    StockExchangeLocalization.ExchangeNameKey, RecipeExchange)
                .Input(1103, 8) // 钢材
                .Input(1108, 4) // 石材
                .Input(1110, 4) // 玻璃
                .Input(1303, 1) // 处理器
                .Output("exchange", 1)
                .Grid(2, 3, 14) // 2314
                .TimeSpend(180)
                .Handcraft(false)
                .Configure(proto =>
                {
                    proto.GridIndex = RecipeGridIndexExchange;
                    proto.Description = StockExchangeLocalization.RecipeDescriptionKey;
                });

            int techId = UnlockTechId.Value;
            if (techId > 0)
            {
                recipe.UnlockByTech(techId);
            }
            ExchangeRecipe = recipe.Build();
            Registered = true;

            LogAlways($"[DSPCore/StockExchange] Data registered: coin={CoinItem.ID}, building={ExchangeItem.ID}, recipe={ExchangeRecipe.ID}, model={ExchangeItem.ModelIndex}");
        }

        /// <summary>
        /// DSPCore DataPostLoad：原型缓存与基础图标已经就绪，再应用本模组的金色涂装与调色图标。
        /// </summary>
        private static void ApplyClientPresentation()
        {
            try
            {
                var model = ExchangeItem != null && ExchangeItem.ModelIndex > 0 ? LDB.models.Select(ExchangeItem.ModelIndex) : null;
                var src = LDB.models.Select(VanillaModelFractionator);
                if (model != null && model.prefabDesc != null && src != null && src.prefabDesc != null)
                {
                    // CloneBuilding 已深克隆这些值；这里保留显式覆盖，确保 prefab 参数始终跟随原版分馏塔。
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

                // DSPCore 已负责加载内嵌能量币图标；这里只为交易所生成运行时金色调色版。
                TryApplyGoldFractionatorIcon();
                Instance?.Logger.LogInfo("protos ready: energy-coin exchange registered on DSPCore");
            }
            catch (Exception e)
            {
                LogError("DataPostLoad presentation failed", e);
            }
        }

        /// <summary>把模型的第一个材质（主体）换成金色副本；玻璃/黑色材质保持原样。</summary>
        private static void TintModel(ModelProto model, Color color)
        {
            var desc = model.prefabDesc;
            if (desc == null)
            {
                return;
            }

            if (desc.lodMaterials != null)
            {
                for (int lod = 0; lod < desc.lodMaterials.Length; lod++)
                {
                    var mats = desc.lodMaterials[lod];
                    if (mats == null)
                    {
                        continue;
                    }
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (i != 0 || mats[i] == null)
                        {
                            continue;
                        }
                        var tinted = new Material(mats[i]) { color = color };
                        desc.lodMaterials[lod][i] = tinted;
                    }
                }
            }

            if (desc.materials != null && desc.materials.Length > 0 && desc.materials[0] != null)
            {
                desc.materials[0] = new Material(desc.materials[0]) { color = color };
            }
        }

        private static Sprite goldExchangeIconSprite;

        /// <summary>把原版分馏塔图标按金色模型调色，作为交易所物品图标（纯运行时着色，不依赖外部贴图文件）。</summary>
        private static void TryApplyGoldFractionatorIcon()
        {
            try
            {
                var srcItem = LDB.items.Select(VanillaItemFractionator);
                var sp = srcItem != null ? srcItem.iconSprite : null;
                if (sp == null)
                {
                    Instance?.Logger.LogWarning("[icon] vanilla fractionator sprite missing");
                    return;
                }
                var tex = sp.texture;
                LogAlways(string.Format("[icon] frac sprite tex={0} readable={1} size={2}x{3} rect={4}",
                    tex != null ? tex.name : "null", tex != null && tex.isReadable,
                    tex != null ? tex.width : 0, tex != null ? tex.height : 0, sp.rect));
                if (tex == null || !tex.isReadable)
                {
                    return;
                }
                int w = (int)sp.rect.width;
                int h = (int)sp.rect.height;
                var pixels = tex.GetPixels((int)sp.rect.x, (int)sp.rect.y, w, h);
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
                var tinted = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tinted.SetPixels(pixels);
                tinted.Apply();
                goldExchangeIconSprite = Sprite.Create(tinted, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f);
                if (ExchangeItem != null)
                {
                    SetItemIconSprite(ExchangeItem, goldExchangeIconSprite);
                }
                LogAlways("[icon] gold fractionator icon applied: " + w + "x" + h);
            }
            catch (Exception e)
            {
                LogError("fractionator icon tint failed", e);
            }
        }

        /// <summary>ItemProto.iconSprite 是只读属性，通过私有字段 _iconSprite 替换为运行时调色 Sprite。</summary>
        private static void SetItemIconSprite(ItemProto item, Sprite sprite)
        {
            var field = typeof(ItemProto).GetField("_iconSprite", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            field?.SetValue(item, sprite);
        }

        private static void Cleanup()
        {
            if (cleanedUp)
            {
                return;
            }
            cleanedUp = true;
            try
            {
                UiRuntime.Shutdown();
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
            if (errorLogged++ > 20)
            {
                return;
            }
            Instance?.Logger.LogError($"{what}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
        }

        internal static void LogInfo(string msg)
        {
            if (VerboseLog != null && VerboseLog.Value)
            {
                Instance?.Logger.LogInfo(msg);
            }
        }

        /// <summary>无条件写日志（开发辅助用，不受 VerboseLog 控制）。</summary>
        internal static void LogAlways(string msg)
        {
            Instance?.Logger.LogInfo(msg);
        }
    }
}
