# 遐想 · Xiaxiang

本地优先的 AI 角色聊天桌面应用。Windows 原生（.NET 10 + WPF），数据只存在你自己的电脑上。

![主界面](文檔/演示截图/main.png)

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
| **世界书** | 关键字命中的设定集；支持 SillyTavern 格式导入；可指定插入到系统级 / 角色级 / 对话级 |
| **记忆** | 从对话里抽取长期事实；可手动整理、可自动整理；可用另一个模型做「抽取 → 审核」两段式 |
| **导入导出** | 对话导出 Markdown、聊天记录导入（`.jsonl` / `.json`）、整包 zip 备份与还原 |
| **本地模型** | Ollama、LM Studio、llama.cpp —— 本机端点不用填 Key，地址会自动补 `/v1` |
| **界面** | 简体 / 繁体即时切换、全屏、深色主题、动画 |

### 世界书

给角色绑定设定书，只有关键字命中时才注入提示词。每条可以单独指定插入位置。

![世界书](文檔/演示截图/worldbook-entry.png)

### 记忆

从对话里抽取「以后还用得上」的事实存下来，每轮带着。可以只看、改、删。

![记忆](文檔/演示截图/记忆-导入导出.png)

记忆条目能导出成 JSON（自有格式，不套世界书——避免把私事变成别人的设定），再导入到别的角色。

### 设置

![设置](文檔/演示截图/settings-简体.png)

## 开始用

### 方式一：直接用

到 [Releases](../../releases) 下。三个文件是同一份程序，区别只在怎么装：

| 下载 | 大小 | 适合谁 |
|---|---|---|
| **`Xiaxiang-Setup-0.1.0.exe`** | 43 MB | **大多数人选这个。** 双击安装，开始菜单有图标，能从「应用和功能」里卸载；卸载时会问数据要不要一起删 |
| `Xiaxiang-standalone.zip` | 57 MB | 不想安装、解压就用的人。绿色版，删掉文件夹就算卸载 |
| `Xiaxiang.exe` | 2.6 MB | 已经装过 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) 的人，只要一个文件 |

安装包和绿色版都自带运行环境，**不需要另外装 .NET**。

装好或解压后：

1. 双击打开，首次启动会引导你填 API Key
2. 点「＋ 导入角色卡」选一张卡

支持任何 OpenAI 相容接口（DeepSeek、OpenAI、OpenRouter、DashScope、自架服务）。

### 方式二：本地模型

设置 → 连接与模型 → 服务商选「自定义」：

```
端点     http://localhost:11434/v1     （Ollama 的默认地址）
API Key  留空
模型 ID  qwen2.5:7b                   （ollama list 里看到的那个）
```

点「取得模型清单」验证能读到，就可以聊了。

![本地模型](文檔/演示截图/settings-本地端点.png)

## 自己编译

需要 .NET 10 SDK。

```powershell
cd chat-client
dotnet build -c Release
dotnet publish -c Release -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true --self-contained false -o publish
```

产物是 `publish\Xiaxiang.exe`，单文件，**但需要机器上装有 .NET 10 Desktop Runtime**——
上面的命令用的是「框架依赖」发布（体积小，约 2.6 MB）。

想做成免装运行时的版本，去掉 `--self-contained false`：

```powershell
dotnet publish -c Release -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true --self-contained true -o publish
```

体积会涨到 70 MB 左右，但双击就能跑。

## 数据在哪

```
%LOCALAPPDATA%\Xiaxiang\
├─ data.db      角色、对话、消息、世界书、记忆、设置
├─ avatars\     头像
└─ logs\        记忆整理失败时的诊断日志
```

备份有两个办法：设置 → 数据 → **备份**（打包 zip），或者直接复制上面这个文件夹。

API Key 用 Windows DPAPI 加密存储，换台机器或换个用户账户都解不开。

## 花费

如果你用 DeepSeek，实测 30 轮对话约 **2 分钱**（空闲时段），一次记忆整理约 0.1 分钱。
详细数据和单价见 [`文檔/成本.md`](文檔/成本.md)。

## 几个设计选择

- **不做云端同步**。隐私是这个项目的前提，不是附加功能。
- **不做向量检索**。记忆量级还小，全带比检索更简单也更准。
- **世界书和记忆分开**。前者是作者的设定，后者是你的经历，混在一起会互相污染。
- **只在必要处用动画**。动透明度和位移，不动宽高——后者会让长列表掉帧。
- **双脑默认关闭**。两段式更干净但更慢更贵，实测在 DeepSeek 上收益不明显。

## 路线图

- [ ] 消息列表虚拟化（长对话现在会卡）
- [ ] 增量整理的「按截断触发」：内容被挤出上下文之前先整理
- [ ] 上下文上限与成本提示
- [ ] API Key 改用 Windows 凭据保险箱
- [ ] 分支对话、群聊、TTS
- [ ] 跨平台（需先拆出 UI 无关的核心库，再重写界面层）

## 免责声明

- 本程序只是客户端，对话内容由你所配置的模型生成，不代表本项目观点
- 角色卡、头像等素材的版权归各自作者，请自行确认使用权限
- 使用云端 API 产生的费用由你自己承担

## 文档

`文檔/` 里是开发过程中写的说明：世界书、记忆、成本实测、架构、动画、窗口行为等。
其中 [`專案狀態.md`](專案狀態.md) 记录了当前进度、已知问题和踩过的坑。

## 许可

[AGPL-3.0](LICENSE)。

简单说：你可以自由使用、修改、分发；如果你改了并且通过网络提供服务，需要公开源码。
