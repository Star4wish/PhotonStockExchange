# Changelog / 更新日志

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
