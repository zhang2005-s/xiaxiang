# 角色聊天客户端 · v1 规格

专案代号：未定（`chat-client`）
状态：草案，等确认后冻结
日期：2026-12-02

---

## 1. 目标

一个 Windows 上可双击执行的原生程式，本地资料库与介面在同一个程式内，
不需要启动伺服器、不需要浏览器、不需要网路（除呼叫模型 API）。

**v1 验收标准（唯一标准）**

> 双击开启 → 汇入一张 V2 角色卡 PNG → 填 API key → 串流聊满三句 → 关掉重开后对话还在。

达成即 v1 完成，其余一律不做。

---

## 2. 非目标（v1 明确不做）

世界书、分支、群聊、正则、脚本、TTS、图片生成、云端同步、
角色卡参数覆写、讯息全文搜索、多语言介面、主题商店。

这些全部记在 §10 停车场，不进 v1。

---

## 3. 介面：只有两个画面

### 3.1 聊天屏（首屏）

```
┌──────────────────────────────┐
│  ← 小雪            ?  ?  ?  │   角色名可点（就地改名）
├──────────────────────────────┤
│                              │
│   讯息流（可卷动）            │
│                              │
├──────────────────────────────┤
│ [ 说话…            ]  [送出] │
└──────────────────────────────┘
```

- 首屏**只出现**角色名、讯息流、输入框。没有任何设定项、没有任何开关。
- 角色名可点：就地编辑名字与头像（不跳页）。
- 右上 `?` 展开设定抽屉；`?` 留给「角色卡参数」（v2，先不实作，按钮不出现）。
- 每条讯息：滑过出现「复制 / 重新生成」两个动作，其余收进长按选单。
- 串流中显示光标，`Esc` 或「停止」中止（保留已生成内容）。

### 3.2 设定抽屉

从右侧滑出，一页到底，**最多八项**：

| # | 项目 | 型别 |
|---|---|---|
| 1 | 模型 | 下拉（DeepSeek / 自订 OpenAI 相容） |
| 2 | API Key | 密码框（存本机，明码加密待定） |
| 3 | 上下文长度 | 数字 |
| 4 | 最大回复长度 | 数字 |
| 5 | 流式输出 | 开关 |
| 6 | 温度 | 滑杆 + 数字 |
| 7 | 你的名字（人设） | 文字 |
| 8 | 汇入角色卡 | 按钮 |

其他生成参数（Top P、频率惩罚、存在惩罚、备选数量）v1 **不显示**，
一律用固定预设值，写在程式常数里。要调，等 v2 的「进阶」折叠区。

---

## 4. 资料模型（SQLite，五张表）

```sql
characters(
  id            TEXT PRIMARY KEY,   -- uuid
  name          TEXT NOT NULL,
  avatar_path   TEXT,               -- 相对路径
  description   TEXT,
  personality   TEXT,
  scenario      TEXT,
  first_mes     TEXT,
  mes_example   TEXT,
  raw_json      TEXT,               -- 原始卡 JSON 备份，栏位遗失时可救
  created_at    INTEGER,
  updated_at    INTEGER
)

chats(
  id            TEXT PRIMARY KEY,
  character_id  TEXT NOT NULL REFERENCES characters(id),
  title         TEXT,
  created_at    INTEGER,
  updated_at    INTEGER,
  last_message_at INTEGER
)

messages(
  id            TEXT PRIMARY KEY,
  chat_id       TEXT NOT NULL REFERENCES chats(id),
  role          TEXT NOT NULL,      -- user | assistant | system
  content       TEXT NOT NULL,      -- 永远存纯文字，不存渲染后 HTML
  parent_id     TEXT,               -- 分支用，v1 一律 NULL，栏位先留
  created_at    INTEGER
)

settings(
  key           TEXT PRIMARY KEY,
  value         TEXT NOT NULL       -- JSON 编码
)

assets(
  id            TEXT PRIMARY KEY,
  kind          TEXT,               -- avatar | card_png
  path          TEXT NOT NULL,
  bytes         INTEGER,
  created_at    INTEGER
)
```

规则：
- 讯息只存纯文字。以后做全文搜索才有东西可索引。
- `parent_id` 留着，v1 不用，避免以后迁移。
- 设定值一律 JSON 字串，型别转换在程式层。

---

## 5. 提示词组装 v0

```
system =  描述 + 性格 + 场景 + 示例对话 + 预设人设
messages = 最近 N 条历史（依上下文长度裁切，从最旧开始丢）
```

- 不做世界书、不做指令模板、不做作者注记。
- 裁切用粗略估算（1 token ≈ 1.5 中文字），不做精确 tokenizer。
- 卡片缺哪个栏位就跳过，不要塞空字串。

---

## 6. 技术选型

> 2026-12-02 修订：原定 Flutter，因本机无 Flutter 与 VS Build Tools，
> 且 Flutter SDK 下载 1.8 GB（实测约 0.2 MB/s，需 2.5 小时），改用已安装的 .NET 10 + WPF。
> 好处是同样为原生视窗程式（非 WebView）、编译 6 秒、单档 exe 可直接发布。
> 手机端走向（.NET MAUI 或 Avalonia）留到桌面版稳定后再定。

| 层 | 选择 | 理由 |
|---|---|---|
| UI | WPF（.NET 10，Windows 原生控制项） | 已安装、原生渲染、无网页感 |
| 状态 | 轻量 MVVM（INotifyPropertyChanged + ObservableCollection） | v1 不需要框架，减少依赖 |
| 资料库 | Microsoft.Data.Sqlite（M2 引入） | 单档、可直查、FTS5 可用 |
| 网路 | HttpClient + SSE 手写解析（M3） | 串流可控，错误可读 |
| 打包 | `dotnet publish --self-contained` 单档 exe | 双击即开，不需安装执行环境 |

档案布局：

```
AiChatClient.csproj
App.xaml                色票、按钮与输入框样式
MainWindow.xaml         聊天屏 + 设定抽屉
MainWindow.xaml.cs      假资料对话、事件处理
Models/Models.cs        ChatMessage / CharacterProfile / GenSettings
（M2 起）
Data/Db.cs              SQLite schema 与 DAO
Services/CardImporter.cs PNG 内嵌 JSON 解析
```

---

## 7. 全局搜索 v1

快捷键 `Ctrl+K`（桌面）；手机版顶部图示。

- 三组固定顺序：**设置 → 生成参数 → 角色**
- **空组整组不渲染**（连标题也不出）
- 组标题右侧显示总命中数
- 组内：前缀命中 > 子串命中；上限 5 条，其余显示「还有 N 笔」
- 匹配片段高亮；设定项显示当前值
- 上下键移动、Enter 跳转、Esc 关闭
- 无结果：一行「没有符合的项目」

跳转：

| 组 | 来源 | 点击后 |
|---|---|---|
| 设置 | 设定抽屉内的 8 项 | 打开抽屉并高亮该项 |
| 生成参数 | 同上（温度、长度等） | 同上 |
| 角色 | 角色名、标签 | 打开该角色 |

实作：记忆体比对即可，不建索引。搜索核心用 provider 注册制，
v1 只有一个内建 provider（扫全部设定项与角色），介面留给未来。

---

## 8. 界面约束（硬规则）

1. 图示按钮**一律带文字**，不允许只有图示 + 悬停提示。
2. 首屏不出现任何设定项。
3. 设定项最多一层，不允许「二级设定页」。
4. 所有数值输入都必须同时可直接输入（不只有滑杆）。
5. 破坏性操作（删角色、删对话）一律二次确认。
6. 没有任何功能藏在右键或长按里当唯一入口。
7. 空状态必须有文字说明，不留白画面。

---

## 9. 里程碑

### M1 骨架 + 假资料
- 建立 Flutter 专案、drift 五张表、聊天屏、设定抽屉
- 讯息流用假资料；送出讯息后出现使用者讯息与假回复
- **验收**：Windows 上双击启动，输入文字送出，画面正确；中文输入法可正常组字

### M2 汇入角色卡
- 选 PNG → 解析 `chara`（V2）与 `ccv3`（V3）chunk → base64 解 JSON → 入库
- 头像写入 assets，聊天屏显示名字与头像
- **验收**：汇入一张卡的 PNG，名字与头像正确；再汇第二张不覆盖第一张

### M3 真实串流
- 设定抽屉填 key、选模型；呼叫 DeepSeek `/chat/completions`（stream）
- 逐字显示；停止按钮；错误讯息可读（401、429、断网）
- **验收**：三句对话完成；拔网路有明确提示，不白屏

### M4 打包
- GitHub Actions 产出 exe 压缩包
- **验收**：另一台 Windows 下载解压即可执行

---

## 10. 停车场（记下来，不讨论）

- 角色卡参数与全域覆写（继承规则：单卡 > 全域，未设定则跟随全域）
- 讯息全文搜索（FTS5 trigram，中文子串）
- 世界书、分支、群聊
- 正则式显示替换
- 脚本沙箱（QuickJS/WASM）
- 拼音首字母搜索
- 多设备同步、汇出 EPUB
- 主题与字体自订

---

## 11. 待定

- 专案名称
- 模型清单：v1 只做 DeepSeek + 自订 OpenAI 相容端点
- API key 储存方式：明码 vs 系统凭证（Windows Credential Manager）
- 删除角色的连带范围（v1：连对话一起删，需确认）
