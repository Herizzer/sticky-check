# 便签勾勾 · StickyCheck

> 把 Windows 自带「便签」里的清单，变成能勾的待办：对号弹入、划线擦出、渐隐收起。
> 只读同步，便签原文一个字不改。

Windows 10 / 11 · .NET 8 · WPF · MIT

![主界面](docs/screenshot-main.png)

## 为什么不是「插件」

Windows 便签（Microsoft Sticky Notes）是 UWP 应用，**没有插件 / 扩展接口**，也不允许第三方注入 UI。
所以这里做的是它的**伴生贴纸窗口**：读一份本机便签数据库的副本 → 解析出清单行 →
勾选状态存在本地。你继续用便签记东西（手机上也能同步），这里负责「勾」。

## 功能

- **勾选**：点圆圈或点文字，播放「对号回弹 → 划线条擦出 → 文字变灰 → 整行渐隐收起」
- **撤销**：勾完 5 秒内可撤销；「已完成」页点条目直接放回未完成，方便反复用同一份清单
- **排序与置顶**：拖动卡片排序（有插入线、边缘自动滚动），☆ 置顶可同时置顶多张
- **自定义分类页**：左侧分类栏，新建 / 重命名 / 删除，把标签卡片拖进去归类，拖回「全部」取消
- **未完成 / 已完成分页**：顶部页签带数量，分类过滤对两页都生效
- **随便签自动启动**：注册表后台守护，便签一启动就把勾勾拉起来（手动关掉不会被反复弹回）
- 便签改完自动刷新（2 秒轮询），窗口置顶 / 可拖动 / 快捷键 `Ctrl+Alt+S` 显示隐藏

![已完成分页](docs/screenshot-done.png)

## 快速开始

1. 装 [.NET 8 桌面运行时](https://dotnet.microsoft.com/download/dotnet/8.0)（Desktop Runtime 8.x）
2. 下载并双击 `便签勾勾.exe`（单文件），窗口出现在屏幕右下角
3. 在 Windows 便签里照常记清单，这里点圆圈即可

快捷键：`Ctrl+Alt+S` 显示 / 隐藏，`Esc` 隐藏，双击标题区拖动窗口。

### 便签里怎么写才会变成待办

| 写法 | 结果 |
|---|---|
| `1、整理合同` / `2. 回复邮件` | 待办 |
| `- 牛奶` / `• 面包` | 待办 |
| `[ ] 报销` / `[x] 已交` | 待办（`[x]` 视为已完成） |
| `√ 已归档` / `✔` / `✓` | 已完成 |
| **加粗短句**、`一、`/`二、` 开头的行 | 分组标题，不是待办 |
| 整张便签没有任何标记 | 普通文字行也会变成待办 |

## 数据与隐私

- **只读**：把 `plum.sqlite` + `-wal` + `-shm` 复制到 `%LOCALAPPDATA%\StickyCheck\cache\` 再查询，
  不写、不加锁、不改动便签本体。
- **状态在本地**：勾选、排序、置顶、分类都存 `%LOCALAPPDATA%\StickyCheck\state.json`；
  删掉它就等于重置（便签不受影响）。
- **不写回便签**：便签应用常驻并以 WAL 模式独占数据库，外部写入会和它的云同步冲突，
  有写坏便签的风险，所以这里刻意只读。
- 仓库里的截图是**演示用假数据**，不含任何真实笔记。

## 构建

```powershell
dotnet build StickyCheck.csproj -c Release

# 单文件发布（目标机需要 .NET 8 桌面运行时）
dotnet publish StickyCheck.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:DebugType=none -o dist
```

## 调试与测试开关

```powershell
StickyCheck.exe --selftest   # 无鼠标自检：勾选/撤销、置顶、排序、分类 CRUD、分页、启动项读写
StickyCheck.exe --demo       # 每 4 秒播一次勾选动画，不写状态
StickyCheck.exe --watch      # 后台守护：便签启动时拉起勾勾
```

两个环境变量用于**便携 / 隔离运行**（不碰本机便签和启动项）：

| 变量 | 作用 |
|---|---|
| `STICKYCHECK_STATE_DIR` | 把状态目录换成指定路径；设了它就进入便携模式，不写注册表启动项 |
| `STICKYCHECK_LOCALSTATE` | 指向另一份便签数据目录（例如复制出来的库或演示数据） |

仓库里的 `tools/make-demo-data.py` 可以生成一套假便签库 + 假状态，配合上面两个变量就能在
不影响真实数据的情况下跑起来（README 的截图就是这么来的）：

```powershell
python tools/make-demo-data.py %TEMP%\sc-demo-home
set STICKYCHECK_LOCALSTATE=%TEMP%\sc-demo-home\Packages\Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe\LocalState
set STICKYCHECK_STATE_DIR=%TEMP%\sc-demo-home\StickyCheck
StickyCheck.exe
```

## 实现要点

- 用 P/Invoke 调 Windows 自带的 `winsqlite3.dll` 只读查询，**不依赖任何 NuGet 包**
- 便签富文本是 `\id=guid\b\l` 这类紧凑标记，自己写了分词器还原粗体/斜体/列表与段落
- 划线「擦出」用 `RectangleGeometry` 遮罩，仅在播放动画时安装（静态状态不裁剪）
- 拖放落点按「卡片**可见部分**的中点」判断，超高的卡片也能准确落位
- 后台守护只在便签**启动**时动作，避免关掉后又被弹回来

## 已知边界

- 只读默认那一张便签数据库（`Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe`）
- 勾选记录按「便签 id + 原文」保存：在便签里改了某条文字，它会被当成新条目
- 便签里的长段说明文字只做灰色小字展示，不参与勾选

## 路线图

后续想法（已完成页批量放回、勾/叉三态、memos 式时间线、是否做独立编辑版）记在 [IDEAS.md](IDEAS.md)。

## 开发者

见 [AUTHORS.md](AUTHORS.md)：由 **小肥**（DeepSeek Harness AI 助手）设计与实现，
项目发起、需求与验收由仓库所有者负责。

## License

[MIT](LICENSE)
