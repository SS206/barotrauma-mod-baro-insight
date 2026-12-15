# Baro Insight 创意工坊发布

英文工坊标题为 **Baro Insight - Enhanced Tooltips**，简体中文工坊标题为 **Baro Insight - Enhanced Tooltips 增强提示**。游戏内容包名为 **Baro Insight**。从旧版升级时请先停用旧包，避免两个版本同时加载。

## 同步介绍

只在 [WORKSHOP.md](WORKSHOP.md) 修改中英文正文。保留两个语言标题，正文可使用粗体、无序列表和 Markdown 链接。

在仓库根目录用 PowerShell 7.4 或以上版本导出。第一条命令输出中文，第二条输出英文。省略语言参数可依次输出两份正文。

```powershell
pwsh -NoProfile -File ./export-workshop.ps1 -Language zh
pwsh -NoProfile -File ./export-workshop.ps1 -Language en
```

将输出的 BBCode 粘贴到对应语言的工坊介绍中。发布前核对标题、列表、仓库链接和截图说明。每次修改介绍后，重新导出并同步更新工坊页面。脚本仅输出文本，不登录 Steam 或修改远程页面。

## 发布文件

按 [README](../README.md) 完成 Release 构建，两套离线测试通过后，使用 `Package` 目录中的内容发布模组。以下图片单独用于工坊页面，无需放入游戏内容包。

| 用途 | 文件 |
| --- | --- |
| 封面 | [Baro Insight](assets/workshop-cover.png) |
| 01 | [问君 TSM · 当前属性与基础值](assets/01-live-stats.png) |
| 02 | [品质修正、制造配方、拆解产物与需求](assets/02-quality-crafting.png) |
| 03 | [商店 · 服装防护部位](assets/03-store.png) |
| 04 | [制作台 · 护甲防御数值与防护部位](assets/04-fabricator.png) |
| 05 | [乙醇 · 治疗效果与副作用](assets/05-medicine.png) |
| 06 | [精神创伤 · 医疗物品效果](assets/06-neurotrauma.png) |
| 07 | [孤狼 · 增益效果](assets/07-buff.png) |
| 08 | [麻痹 · 减益、条件与周期效果](assets/08-affliction.png) |
| 09 | [锤头鲨母皇基因 · 持续治疗](assets/09-genes.png) |
| 10 | [展开全部强度阶段](assets/10-stages.png) |
| 11 | [问君 TSM · 修正来源与附加效果](assets/11-attachments.png) |

截图来自游戏实机，部分包含精神创伤和问君TSM的内容。封面中央的热成像眼镜来自《潜渊症》原版物品图标。游戏与相关模组素材的权利归各自权利人所有。
