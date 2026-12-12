# Item Insight

《潜渊症》（Barotrauma）**纯客户端**原生 C# 插件（`IBarotraumaPlugin`，`.NET 8`），为背包、商店与制作台的物品悬浮提示追加隐藏属性与使用效果。

所有数据在运行时直接读取已加载的 `ItemPrefab`、`ItemComponent` 与 `StatusEffect`，兼容原版、DLC 与各类内容包/模组（内置 Neurotrauma CS 特殊脚本医疗物品适配），**不提供服务端程序集，不影响联机同步，不写入存档**。

## 主要功能

- **未鉴定遗传物质**按住情境键可查看研究站的候选基因。每个基因旁是抽中它的概率，上方的强度区间和括号内的概率表示抽中该基因后落入各档的机会。原版 12 种基因各约 8.33%，基础强度为 10%～20%、20%～40%、40%～60% 的概率分别为 50%、33.33%、16.67%。这些数值来自已加载的单抽配方，假设所有候选均满足条件，不计天赋或脚本修正。本次结果在研究完成时才抽取。
- **多界面覆盖**：支持物品栏/背包、商店买卖列表、制作台配方列表悬浮提示；护甲防护区域与抗压深度（红字标出）全界面常驻显示，护甲防御数值仅在制作台补齐。
- **动态实时刷新**：按物品实例 + 运行时指纹缓存，插拔配件、装填/更换弹匣或模组动态修改属性时自动刷新提示，非悬停物品零开销。
- **高可读性排版**：
  - 同类创伤按基础值与概率附加值折叠显示（如 `深层组织损伤 3000 (+1500/20%)`），多段小概率自动合并；
  - 过滤纯视觉空爆，爆炸按半径分组独立成行；
  - 药品与正负混合效果拆分为 `治疗`、`增益`、`副作用` 独立行；
  - 武器散射统一以 `°` 显示平均散布，已装填/解析弹药自带散布时补充标注 `x° ([弹药名]: y°)`。
- **按需展开**：按住情境键（默认 `Shift`）查看制造台、配方材料、拆解产出/来源与使用需求；设置中可开关「模组信息」查看序列化属性与状态效果原文。

## 安装

1. 从 Releases 下载最新的 `ItemInsight.zip`，解压至 `<BarotraumaInstallDir>\LocalMods\ItemInsight\`；
2. 在游戏模组列表中启用 `Item Insight`（首次启用代码模组需确认提示，修改 `LocalMods` 文件后重启游戏）。

## 本地构建

环境要求：`.NET 8.0 SDK` 及本机 Barotrauma 安装目录（默认目标版本 `1.15.34.x`）。

```powershell
# 编译并运行打包断言
powershell -ExecutionPolicy Bypass -File .\build-and-package.ps1

# 指定游戏目录或直接部署到 LocalMods
powershell -ExecutionPolicy Bypass -File .\build-and-package.ps1 -GameDir "<BarotraumaInstallDir>" -DeployToLocalMods

# 仅编译客户端 DLL
dotnet build ItemInsight.sln -c Release -p:GameDir="<BarotraumaInstallDir>"
```

## 设置与控制台命令

- **设置项**（客户端独立，不同步）：`iteminfo.enabled`（总开关）、`iteminfo.modding`（模组信息段落）、`iteminfo.deduplicate`（与原版提示去重）。
- **调试命令**（仅本地执行）：`iteminfo.dump`（输出当前选中物品的描述）、`iteminfo.dumpall`（导出所有已加载物品描述到 `ItemInsight-dump.txt`）。

## 许可证

MIT，详见 [LICENSE](LICENSE)。
