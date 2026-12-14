# 遐想 · Xiaxiang

本地优先的 AI 角色聊天桌面应用。Windows 原生（.NET 10 + WPF），数据只存在你自己的电脑上。

![主界面](文档/演示截图/main.png)

[![License: AGPL v3](https://img.shields.io/badge/License-AGPL%20v3-blue.svg)](LICENSE)
![Platform: Windows](https://img.shields.io/badge/platform-Windows-lightgrey)
![.NET 10](https://img.shields.io/badge/.NET-10-purple)

## 这是什么

一个给自己用的角色扮演聊天工具：导入角色卡，和角色对话，让它记得你。

没有账号、没有云端、没有订阅。你填自己的 API Key（或者接本地模型），聊的内容只落在本机的 SQLite 里。

界面目前只有简体 / 繁体中文，没有英文。

> 名字取自「遐想」——深夜里一个人的白日梦。英文名是它的拼音，因为 Reverie 这个名字已经被用得太多了。

## 需要什么

| | |
|---|---|
| 系统 | **Windows 10（1809 以上）/ Windows 11**，x64 |
| 运行时 | [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)（约 60 MB，装一次） |
| 磁盘 | 约 15 MB（程序 + 数据库 + 头像） |
| 网络 | 只在调用模型时需要；本地模型可全程离线 |

**macOS 和 Linux 暂不支持。** 界面用的是 WPF，微软没有跨平台版本。
如果以后要做，核心逻辑（数据库、提示词、记忆、世界书）可以复用，但界面层要重写。

## 功能

| | |
|---|---|
| **角色卡** | 导入 PNG / JSON（V1、V2、V3），头像可换，支持圆形裁切 |
| **对话** | 流式回复、停止生成、重新生成、删除单条、多对话、置顶、移动到其他角色 |
| **人物设定** | 描述、性格、场景、开场白、对话范例，四页签管理 |
| **世界书** | 关键字命中的设定集；可指定插入到系统级 / 角色级 / 对话级；能读酒馆导出的 JSON |
| **记忆** | 从对话里抽取长期事实；可手动整理、可自动整理；可用另一个模型做「抽取 → 审核」两段式 |
| **导入导出** | 对话导出 Markdown、聊天记录导入（`.jsonl` / `.json`）、整包 zip 备份与还原 |
| **本地模型** | Ollama、LM Studio、llama.cpp —— 本机端点不用填 Key，地址会自动补 `/v1` |
| **界面** | 简体 / 繁体即时切换、全屏、深色主题、动画 |

### 世界书

给角色绑定设定书，只有关键字命中时才注入提示词。每条可以单独指定插入位置。

![世界书](文档/演示截图/worldbook-entry.png)

### 记忆

从对话里抽取「以后还用得上」的事实存下来，每轮带着。可以只看、改、删。

![记忆](文档/演示截图/记忆-导入导出.png)

记忆条目能导出成 JSON（自有格式，不套世界书——避免把私事变成别人的设定），再导入到别的角色。

### 设置

![设置](文档/演示截图/settings-简体.png)

## 下载

到 [Releases](https://github.com/zhang2005-s/xiaxiang/releases) 下。三个文件是同一份程序，区别只在怎么装：

| 下载 | 大小 | 适合谁 |
|---|---|---|
| **`Xiaxiang-Setup-0.6.0.exe`** | 44 MB | **大多数人选这个。** 双击安装，开始菜单有图标，能从「应用和功能」里卸载；卸载时会问数据要不要一起删 |
| `Xiaxiang-standalone.zip` | 58 MB | 不想安装、解压就用的人。绿色版，删掉文件夹就算卸载 |
| `Xiaxiang.exe` | 3.8 MB | 已经装过 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) 的人，只要一个文件 |

安装包和绿色版都自带运行环境，**不需要另外装 .NET**。

> **国内下载慢？** GitHub 直连常被限速到几十 KB/s。把下载链接的原地址前面拼上
> `https://ghfast.top/` 再打开，实测能快 5~10 倍：
>
> ```
> https://ghfast.top/https://github.com/zhang2005-s/xiaxiang/releases/download/v0.6.0/Xiaxiang-Setup-0.6.0.exe
> ```
>
> 代理是第三方服务，随时可能失效；失效时换 `https://gh-proxy.com/` 前缀试试。

### 从源码编译

需要 .NET 10 SDK。

```powershell
cd chat-client
dotnet build -c Release
dotnet publish -c Release -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true --self-contained false -o publish
```

产物是 `publish\Xiaxiang.exe`，单文件，**需要机器上装有 .NET 10 Desktop Runtime**（框架依赖发布，体积约 3 MB）。

想做成免装运行时的版本，去掉 `--self-contained false` 并加 `-r win-x64`，体积会涨到 70 MB 左右。

安装包的脚本在 `installer\Xiaxiang.iss`，需要 [Inno Setup](https://jrsoftware.org/isinfo.php) 编译。


## 第一次打开

1. 双击打开
2. 首次启动会引导你填 API Key（本地模型可以留空，见下一节）
3. 点左栏「＋ 导入角色卡」选一张卡，就能开始聊

没有账号，不用注册。数据从第一句话起就只存在本机。

## 用什么模型

程序本身不带模型，要接一个 OpenAI 相容的服务。两种选法：

### 云端服务

填服务的端点、API Key、模型 ID 就行。主流云端服务和自架服务都提供 OpenAI 相容接口。

### 本地模型

设置 → 连接与模型 → 服务商选「自定义」：

```
端点     http://localhost:11434/v1     （Ollama 的默认地址）
API Key  留空
模型 ID  ollama list 里看到的那个
```

Ollama、LM Studio、llama.cpp 都可以。本机或内网地址不需要 Key，只填到端口时程序会自动补 `/v1`。
点「取得模型清单」验证能读到，就可以聊了。

![本地模型](文档/演示截图/settings-本地端点.png)

## 从酒馆（SillyTavern）过来

酒馆的导出分成三种文件，格式各不相同。这里按格式分别导入：

| 带什么过来 | 酒馆里导出 | 这里导入 |
|---|---|---|
| 角色卡 | Export → PNG / JSON | 左栏 **＋ 导入角色卡** |
| 聊天记录 | Export as `.jsonl` | 角色右键 **导入对话记录…** |
| 世界书 | Export → JSON | 标题栏 **📖 世界书** → **导入** |

三种走三个入口，也可以只导其中一种。

不支持扩展、正则脚本、快捷回复、酒馆的预设，也不读酒馆的数据目录。
导出成文件的能带过来，依赖酒馆运行时的那部分带不过来。

> 遐想与 SillyTavern 没有关联，不是它的分支或衍生版本，也不由它授权。
> 这里只是读取它导出的一种文件格式，方便你把已有内容带过来。

注意：导入聊天记录带的是**历史**，不是记忆。角色不会因此「认得你」——
要它记住，得用记忆功能整理，或者把设定写进世界书。详见 [`文档/酒馆兼容.md`](文档/酒馆兼容.md)。

## 数据在哪

```
%LOCALAPPDATA%\Xiaxiang\
├─ data.db      角色、对话、消息、世界书、记忆、设置
├─ avatars\     头像
└─ logs\        记忆整理失败时的诊断日志
```

备份有两个办法：设置 → 数据 → **备份**（打包 zip），或者直接复制上面这个文件夹。

API Key 用 Windows DPAPI 加密存储，换台机器或换个用户账户都解不开。

## 路线图

- [ ] 消息列表虚拟化（长对话现在会卡）
- [ ] 增量整理的「按截断触发」：内容被挤出上下文之前先整理
- [ ] 上下文上限提示（填太大时提醒会更慢、更贵）
- [ ] 分支对话、群聊、TTS
- [ ] 跨平台（需先拆出 UI 无关的核心库，再重写界面层）

## 免责声明

- 本程序只是客户端，对话内容由你所配置的模型生成，不代表本项目观点
- 角色卡、头像等素材的版权归各自作者，请自行确认使用权限
- 使用云端 API 产生的费用由你自己承担

## 文档

`文档/` 里是开发过程中写的说明：世界书、记忆、酒馆兼容、架构、动画、窗口行为等。
程序是怎么搭的（数据表、对话数据流、预算分配）见 [`SPEC.md`](SPEC.md)；
将来要做什么见 [`ROADMAP.md`](ROADMAP.md)。

## 许可

[AGPL-3.0](LICENSE)。

简单说：你可以自由使用、修改、分发；如果你改了并且通过网络提供服务，需要公开源码。
