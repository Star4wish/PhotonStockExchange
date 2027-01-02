# Changelog / 更新日志

## 0.3.1

中文：
- **R2 发布包结构修正**：插件路径由 `plugins/DSP-StockExchange/` 改为标准的 `BepInEx/plugins/DSP-StockExchange/`，并补齐根级 `icon.png`（256×256）；`manifest.json` 去掉多余字段、重写简介并保留 GitHub 网址。程序集仍为 0.3.0，无玩法与存档变化。

English:
- **R2 package layout fix**: the plugin now ships under `BepInEx/plugins/DSP-StockExchange/` instead of `plugins/DSP-StockExchange/`, and a root-level `icon.png` (256×256) was added; the manifest was rewritten (extra field removed, new description, GitHub URL kept). The assembly is still 0.3.0 — no gameplay or save changes.

## 0.3.0

中文：
- **DSPCore 0.3.0 全面迁移与 P0/P1/P2 缺陷清零**：
  - 独占拦截 `FractionatorComponent.InternalUpdate`（`HarmonyPriority.High`），彻底消除下游 `item = 0` 幽灵货物与待机动画定格问题（S-C1），并实现与 `DSPQualitySystem` 隔离；
  - 移除主线程 `TickAll()` 与 `GameTick` 双重结算及无锁并发改写，加锁 `entityMutexs`（S-C2），并排除主菜单演示与暂停状态；
  - 全部业务逻辑与补丁改读运行时解析的 `RuntimeCoinId` / `RuntimeExchangeId` / `RuntimeRecipeId`，完全兼容其它 MOD 占用首选号段触发的重映射（S-C3）；
  - 改用 `Mod.BindBuildingWindow` + `CanvasGroup` 对称隐藏/恢复原版 `UIFractionatorWindow`，彻底修复与原版分馏塔直接互切时的隐形问题（S-H1）；
  - 移除手写 `HandleEscape()`，交由 DSPCore 统一 E/Esc 优先级栈；签名补入 `galaxy.seed`/`star.seed`/语言修订号，读档/新档全量复位（S-H2）；
  - `OutputToBelt` 校验 `isOutput0`；区分黑雾摧毁（`KillEntityFinally`）与拆除退款，防止跨星瞬移退包；`RefundPending` 与点槽取回严格按背包实际返回值扣减，绝不删物；按比例保留/换算增产点数（S-H3）；
  - 修正视口钳位、动态光子汇率文案、不可读纹理 `RenderTexture` 回退与配方金色图标同步及纹理释放（S-H4）；
  - 修正 `CreateRecipe` 建造时间单位为 **3.0 秒**（180 tick），统一版本为 `0.3.0`、模型号 `1089`、`website_url` 与 K 线数组复用（S-M1）。
- **经济数值与自动化深度**：
  - 买入方向改为对称千分位累计，杜绝小额阶梯暴税；
  - `PhotonCoinCost` 默认调整为 `10`（硬核=20 / 平衡=10 / 爽玩=1）；
  - 新增可选「星系供需滑点」（每期衰减 30%）与「戴森球光子折扣」（最高减免 30%）；
  - 接入 `ExchangeComponent`（`RegisterComponentForItem`）：限价单开关/阈值 + 1–4 叠集装输出；
  - 接入 `RegisterBlueprint` 原生蓝图参数与 `Shift+C/V` 复制粘贴；
  - 接入原版 `P` 键生产统计、`Mod.Save.Register` 盈亏账本、`Mod.GlobalData` 跨档偏好与 `RegisterProductionProvider`。
- **DSPCore 0.3.0 标准 UI 重制**：
  - 新增 `ExchangeInspectorWindow (520×410)`：输入/产出 `Ui.ItemSlot`（左键点击安全取回缓冲）、`Ui.ProgressBar` 千分位进度条、限价单与集装控件；
  - 新增 `StockTerminalWindow (UiDualNavWindow 1102×787)`：取代旧版互斥双窗，集成全星系分页行情 + 36 期蜡烛 K 线联动、套利排行、已部署交易所 `Ui.CardBrowser`、告警列表、本局盈亏账本与规则设置页；
  - 新增 `MiniTickerOverlay (320×88)` 常驻迷你盯盘浮条，并登记 DSPCore 共享 `MOD` 悬浮球入口（`Mod.AddHudEntry`）。

English:
- Full DSPCore 0.3.0 migration, P0/P1/P2 bug fixes (`InternalUpdate` exclusive prefix, single-source thread-safe ticking, runtime proto ID resolution, `BindBuildingWindow` with `CanvasGroup` hide/restore, safe partial refunds & Dark Fog kill isolation, proliferator `inc` conservation, `3.0s` recipe build time, viewport clamping, and gold icon fallback).
- Economic & automation upgrades: symmetric milli-coin buy settlement, default `PhotonCoinCost = 10`, optional market impact (30% decay/epoch) and Dyson photon discount (up to 30%), `ExchangeComponent` limit orders & 1–4x stacked output, native blueprint copy/paste, vanilla `P` stats, persistent ledger, and global UI preferences.
- Standard DSPCore 0.3.0 UI overhaul: `ExchangeInspectorWindow` (520×410), `StockTerminalWindow` (`UiDualNavWindow`, 1102×787), `MiniTickerOverlay` (320×88), and shared `MOD` HUD ball entries.

## 0.2.0

中文：
- **DSPCore 0.2.0 原生重构**：入口改为 `DspCore.Bind(this)`，唯一旧式框架前置为 DSPCore；彻底移除 CommonAPI、LDBTool 包引用、旧按键/本地化/原型注册 API。
- 能量币、交易所建筑与配方改由 DSPCore Data 阶段稳定键构建器注册：首选 ID 仍为 6008 / 6009 / 6010；旧模型编号 667 已被占用，新版首选 1089（DSPCore 在干净基线亦分配 1089），运行时始终读取稳定解析后的实际 ID。能量币内嵌 PNG 由 DSPCore 图标管线加载，建筑深克隆原版分馏塔并关闭原版分馏容量；物品迁入通过 `Mod.AddTab` 声明的 DSPCore 原生自定义分页，旧版未声明格位不再保留。
- 十项配置改由 DSPCore OptionsSection 托管并显示在游戏「模组设置」；Alt+3/Alt+4 由 DSPCore KeyBind 回调提供并可在原版按键页改绑；每帧输入轮询由 DSPCore Lifecycle 驱动。
- 保留游戏级 Harmony 玩法补丁（交易备用结算、科技解锁、两条拆除退款路径、原版分馏塔窗口展示）；这些补丁经 DSPCore 条件补丁平台装配与诊断。
- 货币/建筑/配方文本迁入 DSPCore 本地化表；旧存档和旧配置兼容不在本次目标内。

English:
- Native DSPCore 0.2.0 refactor: the plugin now binds through `DspCore.Bind(this)` and has no CommonAPI/LDBTool references or calls. Prototype IDs remain 6008/6009/6010 with preferred model 667. All ten settings use DSPCore OptionsSection, hotkeys are DSPCore KeyBind callbacks, and runtime polling uses Lifecycle. Game-level Harmony patches remain for trading, unlock, refunds and the fractionator window.

## 0.1.2

中文：
- 建造配方的配方选择器格位改为 **GridIndex 2314**（建筑页第 3 行第 14 列，原版 `2310 分馏塔` 同一行），配方可在配方选择器「建筑页」正常选取。
- 构造配方注册时显式传入格位，不再依赖「继承产物物品格位」的默认行为（原默认 4310 不在原版两页选择器内）。

English:
- The building recipe now uses **GridIndex 2314** (buildings page, row 3, column 14 — same row as the vanilla Fractionator `2310`), so it can be selected normally from the "Buildings" page of the recipe picker.
- The recipe registration now passes the grid slot explicitly instead of relying on the "inherit the output item's GridIndex" default (previously 4310, which is outside the vanilla two-page picker).

## 0.1.1

中文：
- MOD 改名为 **光子证券交易所**，游戏内建筑名称同步更新。
- 界面支持中英双语：游戏语言为中文时显示中文，其它语言自动显示英文。
- 行情面板点击星系名称，可在星图上添加 / 取消该星系的导航线（同一目标再点一次取消）。
- 使用新的 MOD 图标。
- 新增物品图标：能量币为蓝边白色塑料币面+黄色闪电；交易所为金色分馏塔图标。

English:
- Renamed to **Photon Stock Exchange**; the in-game building name is updated too.
- UI is now bilingual: Chinese when the game language is Chinese, English otherwise.
- Clicking a system name in the market panel toggles its navigation marker on the starmap (click again to clear).
- New mod icon.
- New item icons: energy coin (blue-rimmed white coin with a yellow lightning bolt) and exchange (gold-tinted fractionator icon).

## 0.1.0

中文：
- 首个正式版本：太阳帆 ↔ 能量币按各星系汇率即时兑换，可切换「卖出币 / 买入币 / 兑换光子」三种模式。
- 分馏塔外观建筑，两侧传送带进货、中间传送带出货，无延迟。
- 星系间价格不同，价格每 10 分钟刷新，买卖各收 2% 印花税。
- `Alt+3` 行情面板（全星系最便宜/最贵排行）、`Alt+4` 当前星系 K 线，均可在按键设置中改绑。
- 交易所需要通电；切换模式与拆除建筑都会退还仓内物品；仓内物品随存档保存。

English:
- First release: instant solar sail ↔ energy coin exchange at each system's own rate, with three modes (sell coins / buy coins / buy photons).
- Fractionator-style building: side belts feed in, middle belt outputs, no delay.
- Per-system prices, refreshed every 10 minutes, 2% stamp duty on both sides.
- `Alt+3` market panel (cheapest/dearest systems), `Alt+4` candle chart of the current system; both rebindable.
- The exchange needs power; switching modes and demolishing refund buffered items; the buffer is saved with the game.
