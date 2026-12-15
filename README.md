# Baro Insight

[Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3856623839) | [GitHub 仓库](https://github.com/SS206/barotrauma-mod-baro-insight) | [截图](docs/assets/) | [English](docs/WORKSHOP.md#english) | [问题反馈](https://github.com/SS206/barotrauma-mod-baro-insight/issues)

Baro Insight 是《潜渊症》（Barotrauma）的客户端模组，在原版悬浮提示中补充物品属性、配方和医疗状态的具体数值。支持简体中文和英文，服务器无需安装。

## 功能

将鼠标悬停在物品或状态上即可查看。按住 **Shift** 展开详情，改过键位时使用游戏中绑定的情境命令键。

- **物品栏** | 对比当前属性与基础值，展开查看品质和配件各自带来的变化。装备会标出防护部位，药品会列出治疗效果与副作用。
- **商店与制作台** | 在商品或配方列表中预览成品属性，方便购买或制造前比较。
- **制造与拆解** | 展开查看配方、技能要求和拆解产物。缺少某种材料时，还可以反查哪些物品能拆出它。
- **医疗界面** | 查看增益、伤病和基因的当前效果及本档数值范围，展开后可对比所有强度阶段。

## 模组兼容

使用标准物品组件和状态配置的模组可直接读取。由模组脚本单独计算的效果可能无法完整显示。

**精神创伤（Neurotrauma CS）** 有单独适配。检测到该模组后，Baro Insight 会通过内置效果表补充部分医疗物品的使用条件、成功效果和失败后果。例如，悬停在手术刀上可以查看切开所需的条件，以及操作失败可能造成的出血和撕裂伤。[查看游戏截图](docs/assets/06-neurotrauma.png)

部分截图使用了精神创伤（Neurotrauma CS）和问君TSM的内容来展示兼容效果。

## 技术概览

插件使用 C# 和 .NET 8，通过游戏原生插件接口运行。物品栏优先读取实际物品的组件和装填状态，商店与制作台则读取物品原型和 XML 配置。当前值反映物品自身、品质和配件的贡献，不计入角色技能、天赋或状态加成。

插件缓存物品原型和配方数据，每 0.2 秒检查一次当前悬停物品的变化。设置保存在本地，插件不发送网络消息，也不修改存档。

## 反馈 | Feedback

本模组的大部分代码都是我用AI vibe的，没有仔细审核所有代码。但在实际多人模组服务器测试过两个战役没有发现严重问题。

欢迎在 [GitHub Issues](https://github.com/SS206/barotrauma-mod-baro-insight/issues) 反馈问题、提出建议，或告诉我你希望适配哪些模组。

I vibe-coded most of this mod with AI and haven’t carefully reviewed all of the code. However, I tested it on a modded multiplayer server over two campaigns and found no serious issues.

Bug reports, suggestions and requests for mod compatibility are welcome on [GitHub Issues](https://github.com/SS206/barotrauma-mod-baro-insight/issues).

## 许可

[MIT](LICENSE)
