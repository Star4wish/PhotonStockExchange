# 光子证券交易所 · DSPCore 迁移与 0.2.1 通用 UI 重制说明

## 范围与结论

- 当前源码版本：`0.2.1`，GUID 仍为 `com.xcm.dsp.stockexchange`。
- 基线是 BepInEx 5.4.17 + DSPCore 0.2.0。DSPCore 自身仍需要 BepInEx 5，因此 BepInEx 保留；**CommonAPI、LDBTool 以及模组自己的旧框架代码全部移除**。
- 0.2.0 完成了数据/选项/本地化/条件补丁的 DSPCore 原生重构；**0.2.1 把全部界面改为 DSPCore 通用 UI（UGUI `UiWindow`）**，删除了 IMGUI 自绘代码，也不再改写原版分馏塔窗口的任何控件。
- `release/` 下的 `0.2.0` 包是历史发布物；0.2.1 目前只完成源码、编译与隔离实机验证，尚未重新打包/上传，也未部署到日常游戏环境。
- 旧存档、旧 `.cfg` 续用不在目标范围内，旧版 API 文档（仓库早先的 CommonAPI 段落）仅作历史参考。

## 0.2.0 数据/框架映射（保留）

| 旧实现 | DSPCore 原生实现 |
| --- | --- |
| `[BepInDependency(CommonAPIPlugin.GUID)]`、CommonAPI 子模块声明 | `[BepInDependency(DSPCorePlugin.PluginGuid)]`、`DspCore.Bind(this)`、`ModContext` |
| `Config.Bind` / `ConfigEntry<T>` | `Mod.OptionsSection(...).ForSettingsPage()`、`OptionEntry<T>`；共 10 项，保留原 Section/Key/默认值 |
| `LocalizationModule.RegisterTranslation` | `Mod.Localization.SetDefaultLanguage` + `Mod.Text(key, "zh-CN"/"en-US", ...)`，原型与按键只携带稳定文本键 |
| `CustomKeyBindSystem.RegisterKeyBindWithReturn` + `PressKeyBind.keyValue` | `Mod.KeyBind(...)` 回调 `UiRuntime.ToggleMarketPanel/ToggleChartPanel`，默认 `Alt+Alpha3` / `Alt+Alpha4` |
| `ProtoRegistry.RegisterItem/RegisterRecipe/RegisterModel`、`onLoadingFinished` | `mod.Data`：`CreateItem`、`CloneBuilding`、`CreateRecipe`、`ConfigurePrefab`；`mod.DataPostLoad`：金色材质与图标调色 |
| `MonoBehaviour.Update` 驱动交易与点击 | `Lifecycle.OnUpdate(UiRuntime.UpdateRuntime)`；已无任何自绘 MonoBehaviour（原 `MarketOverlay` 已删除） |
| 手工 `Harmony.CreateAndPatchAll` | `DSPCore.Patches.Register(...)` 条件装配 `Harmony.PatchAll`，销毁时 `UnpatchSelf` |

稳定内容键：能量币 `energy-coin` → 首选 `6008`；交易所 `exchange` → 物品首选 `6009`、模型首选 `1089`；配方 `exchange-recipe` → `6010`。配方建筑页格位 `2314` 不变（`.Grid(2, 3, 14)` + `proto.GridIndex = 2314`）；建造栏 `.BuildBar(category: 4, row: 1, index: 10)` → `BuildIndex=410`。物品走 `Mod.AddTab("market", ...)` 的原生 `TabSlot`，不再写旧版未声明的物品格位。模型 667 在干净基线被占用，首选改为 1089，运行期始终读 `ExchangeItem.ModelIndex`。

## 0.2.1 通用 UI 重制

### 文件变化

| 文件 | 状态 | 职责 |
| --- | --- | --- |
| `src/MarketOverlay.cs` | **已删除** | 旧 IMGUI：`OnGUI`/`GUIStyle`/`GUI.DrawTexture`/手写像素纹理/红叉纹理/鼠标命中矩形全部移除 |
| `src/UiRuntime.cs` | 新增 | DSPCore KeyBind 回调、`Lifecycle.OnUpdate` 每帧驱动 `ExchangeLogic.TickAll` 与 Esc 关闭行情/K 线、窗口就绪判断与懒创建入口 |
| `src/MarketWindow.cs` | 新增 | 行情窗口 `: UiWindow`，560×398，默认左上角；当前星系报价/税后买卖价/光子兑换/期号税率 + 最便宜/最贵各 6 个星系 |
| `src/ChartWindow.cs` | 新增 | K 线窗口 `: UiWindow`，420×292，默认右上角；36 根蜡烛（红涨绿跌）+ 4 条价格刻度/网格 + 现价线 + 底栏说明 |
| `src/ExchangeWindow.cs` | 新增 | 交易所建筑窗口 `: UiWindow`，704×302，默认在行情窗口右侧（left=592, top=16）；状态/模式/基准价/税后买卖价/光子兑换/仓内缓冲 + 三个模式按钮 |
| `src/Patches.cs` | 改写 UI 部分 | 删除 `UIFractionatorWindow._OnUpdate` 换皮补丁与 `AlignTextLeftToTitle` / `HideProductWidgets` / `ApplyPlainStyle`；只保留 `_OnOpen` 后置补丁作为交易所窗口入口 |
| `src/Plugin.cs` | 更新 | 版本 `0.2.1`；KeyBind 回调指向 `UiRuntime`；`Lifecycle.OnUpdate(UiRuntime.UpdateRuntime)`；移除 `AddComponent<MarketOverlay>()`；清理调用 `UiRuntime.Shutdown()` |
| `src/L10N.cs` | 仅注释 | 文案仍按游戏语言中/英切换，供 DSPCore 窗口动态文本使用 |
| `src/DSP-StockExchange.csproj` | 更新 | 版本 `0.2.1`；移除 `UnityEngine.IMGUIModule` 引用（编译产物不再引用 IMGUI 模块） |

### 使用的 DSPCore 通用 UI API

- 窗口壳：`UiWindowManager.CreateWindow<T>`、`UiWindow` 生命周期（`_OnCreate` 只建一次，`_OnOpen` 刷新，`_OnUpdate` 仅在激活且游戏运行时刷新，`_OnClose` 收尾）；标题/面板/右下关闭按钮来自 DSPCore 克隆的原版窗口底板，拖动与位置保留由 `UiWindow` 提供。
- 主题控件：`UiPageLayout.AddCenteredText`（语义色板 `UiTextTone.Body/Title/Muted/Accent/Gold`，防原版 5x HDR 过曝）、`UiPageLayout.CreateFlatPanel`、`UiPageLayout.AddHorizontalDivider`、`UiPageLayout.CreateNavRow`、`UiWindow.AddFlatButton`（`UiFlatButton`）、`UiTextStyle.ResolveColor`、`UiRectTransformUtils.NormalizeRectWithTopLeft`。
- 行情排行：星系名为 `CreateNavRow` 生成的真实 `UnityEngine.UI.Button`，点击直接走 uGUI `onClick` 回调 `ToggleNavigation`；价格是独立右对齐 `Text`。
- K 线图：DSPCore 文档说明通用 UI 不内置图表控件，故用 `UiPageLayout.CreateFlatPanel` / `AddHorizontalDivider` / `AddCenteredText` 组合绘制——1 个带边框绘图区底板、4 条网格线、4 个刻度文本、36×（影线 + 实体）平面控件、1 条现价线、1 个底栏文本。只在周期/星系/配置签名变化时更新几何与颜色，不在 `_OnUpdate` 每帧重建。
- 交易所模式按钮：三个 `UiFlatButton`；当前模式用 `> 标签 <` 前缀 + `uiButton.highlighted = true` 高亮（实测 `Text.color` 会被原版 `UIButton` 每帧按 transitions 重置，`highlighted` 才是其选中态开关）。点击即调用原有 `ExchangeLogic.SetMode`（模式存入 `FractionatorComponent.seed`，切换退还缓冲），状态行与选中态随 `_OnUpdate` 刷新。

### 原版 `UIFractionatorWindow` 的处理

DSPCore 通用 UI 不提供修改原版窗口内部控件的能力（框架说明 §11/§12）。0.2.1 不再尝试改原版控件，而是：

1. 玩家点击交易所建筑时仍放行原版 `UIFractionatorWindow._Open/_OnOpen`，让原版检视状态机保持完整（`active`、`factorySystem`、`fractionatorId`、`_OnClose` 清理 `PlayerAction_Inspect` 均照旧）。
2. `Patches.cs` 仅在 `UIFractionatorWindow._OnOpen` 后置里判断目标是本模组交易所；是则把原版根节点 `SetActive(false)` 隐藏（不改标题/正文/任何子控件），并调用 `ExchangeWindow.OpenForCurrent()`。`ManualBehaviour._Update` 在 `activeInHierarchy=false` 时不会调用原版 `_OnUpdate`，因此原版界面逻辑既不会运行也不会重新显示控件。
3. 界面全部由 `ExchangeWindow` 显示。玩家点该窗口底板的关闭按钮时，`ExchangeWindow._OnClose` 调 `UIGame.ShutFractionatorWindow()` 结束检视（与旧红 X 一致）；原版检视窗口被 Esc/切换目标/建筑消失关闭时，`ExchangeWindow._OnUpdate` 检测到后同步关闭自身。目标直接切换为普通分馏塔时不会误关原版窗口。
4. 真实原版分馏塔（物品 2314）完全不受影响：`_OnOpen` 后置对非交易所目标直接返回，原版窗口照常显示、可交互。

### 交互与生命周期

- `Alt+Alpha3` → `UiRuntime.ToggleMarketPanel()`（行情显示中再按关闭；打开行情会关闭 K 线）；`Alt+Alpha4` → `UiRuntime.ToggleChartPanel()`（互斥关系相反）。`MarketWindow` 与 `ChartWindow` 重写 `IsWindowFunctional() => false`：它们是热键开关的独立悬浮窗，不随原版 `UIGame.ShutAllFunctionWindow()`（打开背包/其它功能窗口/检视建筑前的统一收窗）关闭，保持旧版 IMGUI 面板的手感；交易所窗口 `ExchangeWindow` 保持 `UiWindow` 默认 `IsWindowFunctional()==true`，随功能窗口一起关闭并结束检视。因此行情/K 线可与交易所/原版窗口同时存在，行情(左)与交易所(右，left=592)默认排布不重叠。
- Esc：`UiRuntime.UpdateRuntime` 沿用旧 IMGUI 面板语义，优先关闭行情、其次 K 线；交易所窗口交给原版 `UIGame` 的 Esc 窗口链关闭原版检视后由 `ExchangeWindow._OnUpdate` 同步关闭。
- 刷新签名：行情/图表跟踪 `epoch + 星系 + 相关配置`；交易所窗口跟踪 `fracId/星系/模式/待处理/缓冲/供电比例/价格/报价/光子成本`，仅变化时改文本，避免每帧重建节点或重复赋字符串。
- 窗口静态引用 `Current` 每次使用前检查 `== null || destroyed`；DSPCore 在 `UIRoot._OnDestroy` 调 `FreeAllWindows()` 后，下次按键/或再次打开时会重新 `CreateWindow` 并刷新数据。

## 构建与验证（0.2.1）

```powershell
dotnet build .\src\DSP-StockExchange.csproj -c Release
```

只需游戏携带的 BepInEx 5.4.17 / Harmony 2.5.5 与 `src\refs\DSPCore.dll`（官方 0.2.0，SHA-256 `c012b06b72f70f653664c62d83bad51d5bdfa228ce8e560ace36d8fb9052bcb2`，`Private=false`，不随插件分发）。

最终产物：`src/bin/Release/DSP-StockExchange.dll`，61,952 B，文件版本 0.2.1.0，SHA-256 `FDFB7DB5BBEC08988CFAC6D54FE75B2238B023F9A24FCB30F2B00FC88E78B8F7`（确定性构建，0 警告 0 错误）。

### 离线取证（2026-12-19）

- 反编译 `src/bin/Release/DSP-StockExchange.dll`（ilspycmd 9.1，输出于 `_analysis\ui-migration-photon-021\decompiled\`）检查引用：`DSPCore`、`UnityEngine.CoreModule`、`UnityEngine.UI`、`Assembly-CSharp`、`0Harmony`、`BepInEx`、`UnityEngine.TextRenderingModule`、`UnityEngine.InputLegacyModule`——**无 UnityEngine.IMGUIModule**；反编译源码扫描 `OnGUI|GUIStyle|GUIContent|GUI\.|GUILayout|DrawTexture|GetMouseButtonDown|MarketOverlay` 为 **0 命中**；`Texture2D` 仅在 `Plugin.cs` 的既有分馏塔金色图标运行时调色中出现，不是界面绘制。反编译确认 `MarketWindow`/`ChartWindow` 各有一个 `IsWindowFunctional()` 重写、`ExchangeWindow` 没有。
- 生产源码同名扫描只剩两处说明性注释（ChartWindow.cs/UiRuntime.cs 的「不再使用 IMGUI」）。

### 隔离实机验证（2026-12-19）

环境：官方 DSPCore 0.2.0（plugins + `DSPCore.Preloader.dll`）+ 0.2.1 DLL + 仅测试用探针 `DSPCoreUiProbe`（只读观察 + 驱动）；隔离前备份并整体移走游戏原 `BepInEx\plugins/patchers/config` 与存档目录，结束后原样恢复（DSPGAME 进程 0、原 19 个插件目录、18 个存档文件）。未在真实日常环境（CommonAPI 等其它模组同场）加载。

探针自驱流程与结果（**92 PASS / 0 FAIL**，报告 `_analysis\ui-migration-photon-021\runtime\evidence\ui-probe-report.txt`；首轮/次轮历史报告归档在同级 `runtime\evidence-run1`、`runtime\evidence-run2`）：

1. 等主菜单 LDB/模型/Photon `Registered=true`/`UiWindowManager.Initialized=true` 稳定 5s；`DSPGame.StartGameSkipPrologue` 真实新档（seed 20261219，64 星），约 8s 进入运行态（tick≥180）。
2. 以真实 `EntityData` + `PlanetFactory.AddEntityDataWithComponents` 放置交易所（eid=1, protoId=6009, modelIndex=1089, fractionatorId=1）。
3. `UiRuntime.ToggleMarketPanel()`：窗口 active/可见、名称 `stockexchange-market-window`、尺寸 560×398；标题、当前星系、基准价/税后买卖价/光子/期号税率/两个排行标题/底部提示文本逐项校验；12 个排行格均存在可点击按钮+价格。
4. 对 `market-cheap-row-0` 派发真实 uGUI `PointerClick`：`Player.navigation.indicatorAstroId` 0→3200（Theta Arietis）；再次点击→0，导航标记正确切换/取消。
5. `UiRuntime.ToggleChartPanel()`：行情窗口自动关闭（互斥）；K 线窗口 active/可见、尺寸 420×292；标题含「K 线」与星系名；4 个刻度 1.00/0.91/0.81/0.71 递减；底栏「现价 0.79 ｜ 每格 10 分钟 ｜ 红涨绿跌 ｜ 共 36 格」；36 根蜡烛全部存在，影线/实体颜色一致且全部位于绘图区内（红 18 / 绿 18），现价线位置/颜色正确；再次切换关闭。
6. `PlayerAction_Inspect.SetInspectee(None, 1)` 走真实检视入口：原版 `UIFractionatorWindow` `active=true, fractionatorId=1`，但其根节点 `activeSelf=false/activeInHierarchy=false`；`ExchangeWindow` active/可见、尺寸 704×302、标题「光子证券交易所 #1 · Merope」；状态/基准价/买卖税后/光子/仓内/提示/页脚文本全部匹配；三个模式按钮尺寸 212×30、212×30、232×30，初始模式买入币（seed=2）且恰有一个高亮。
7. 对三个 `UiFlatButton` 依次派发真实 uGUI `PointerClick`：点「兑换光子」→ `seed=3`、状态行切到「兑换光子（币 → 光子）」、光子按钮高亮；点「卖出币」→ `seed=1`、卖出模式+高亮；点「买入币」→ `seed=2`、买入模式+高亮。证明 UGUI 事件→`OnModeClicked`→`ExchangeLogic.SetMode`→界面刷新整条链路可用。
8. 点窗口底板真实关闭按钮（`panel-bg/btn-box/close-wnd-btn`）：`ExchangeWindow.active=false`、原版 `fractionatorWindow.active=false, fractionatorId=0`、`actionInspect.inspectId=0`；再次 `SetInspectee` 可重新打开且原版根节点再次隐藏。
9. 直接调 `UIGame.ShutFractionatorWindow()` 模拟原版 Esc/关闭路径：`ExchangeWindow` 在 `_OnUpdate` 中同步变为非激活，无残留窗口。
10. 放置真实原版分馏塔（物品 2314, eid=2, modelIndex=119, fractionatorId=2）并检视：原版窗口 `active=true` 且 `activeSelf=true` 正常显示（截图 05 可见原版「分馏塔」界面），`ExchangeWindow` 未打开、未被替换。
11. 生命周期：调用 DSPCore `UiWindowManager.FreeAllWindows()`（模拟 `UIRoot._OnDestroy` 回主菜单）→ 旧 `MarketWindow` 标记 destroyed；再 `InitAllWindows()`（模拟重新进入 `_OnOpen`）→ 再次 `ToggleMarketPanel` 得到全新的 `MarketWindow` 实例，active/可见、数据刷新为「当前星系：Merope」，再切换可正常关闭。
12. 独立浮窗行为：重建后的行情打开时调用 `UIGame.ShutAllFunctionWindow()` → 行情仍 active/可见；紧接着走真实 `SetInspectee` 打开交易所 → 行情与交易所窗口**同时可见**，按 `anchoredPosition ± sizeDelta/2` 计算 `marketRight=-288 <= exchangeLeft=-272` 不重叠（截图 06），原版分馏窗仍被正确隐藏；调 `ShutFractionatorWindow()` 后交易所窗口关闭而行情仍打开；随后 `ToggleChartPanel` 关闭行情打开 K 线，K 线打开时再调 `ShutAllFunctionWindow()` → K 线仍 active/可见，再切换可正常关闭。

日志：隔离运行的 `ui-smoke-LogOutput.log` 中插件加载为 `Photon Stock Exchange v0.2.1 bound to DSPCore 0.2.0`，DSPCore 条件补丁 `com.xcm.dsp.stockexchange.gameplay applied`，**无任何 Error/Warning/Fatal 行**。

截图（探针 `ScreenCapture.CaptureScreenshot`，2560×1600）：`_analysis\ui-migration-photon-021\runtime\evidence\shots\01-market.png`（行情）、`02-chart.png`（K 线）、`03-exchange.png`（交易所初始）、`04-exchange-after-clicks.png`（切换模式后，买入币按钮高亮）、`05-vanilla-fractionator.png`（原版分馏塔不受影响）、`06-market-and-exchange.png`（行情+交易所同屏）。控件树文本转储：`dump-market.txt` / `dump-chart.txt` / `dump-exchange.txt` / `dump-market-rebuilt.txt`。可通过 `runtime\run-ui-smoke.ps1` 重放（需要本机游戏环境未被其它会话占用；脚本会隔离并恢复原始 BepInEx/存档）。

### 未覆盖 / 已知边界

- 未真实点击 Alt+3/Alt+4 物理按键或 Esc：探针直接调用 DSPCore KeyBind 注册的 `UiRuntime.ToggleMarketPanel/ToggleChartPanel` 回调与模拟原版检视关闭路径；键位注册本身沿用 0.2.0 已实机验证的 `Mod.KeyBind`。
- 未真实退出到主菜单再重进：以 DSPCore 的 `FreeAllWindows/InitAllWindows` 模拟验证静态引用失效后的重建。
- 未复测交易结算/供电变化时的界面数值刷新（`ExchangeLogic` 未改；本次交易所处于未供电、缓冲 0 状态，只验证了模式切换与文本/按钮刷新）；未做多模组同场、Nebula 联机、窗口拖动后的位置记忆手测。
- 0.2.1 尚未打包 R2、未部署到游戏目录/上传。
