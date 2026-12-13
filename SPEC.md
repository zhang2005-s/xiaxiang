# 技术规格

更新：2026-12-13　版本：0.1.0

这份文件写**这个程序是怎么搭的**：数据长什么样、一次对话的数据怎么流、各模块管什么、哪些是刻意的限制。
用户视角的说明在 `README.md`；将来要做什么在 `ROADMAP.md`。

---

## 1. 定位

一个 Windows 单机应用，把「角色卡 + 对话 + 记忆」这三样东西留在本机。

- 不带模型，接任何 OpenAI 相容接口（云端或本地）
- 不做账号、不做云同步、不收集任何数据
- 单文件分发，数据在 `%LOCALAPPDATA%\Xiaxiang`

## 2. 技术栈

| 层 | 选型 | 说明 |
|---|---|---|
| 语言 / 运行时 | C# / .NET 10 | `net10.0-windows` |
| 界面 | WPF（XAML） | 原生窗口，无 WebView |
| 数据库 | SQLite（`Microsoft.Data.Sqlite`） | WAL 模式，`Pooling=False` |
| HTTP | `HttpClient` + SSE 解析 | 手写串流，不依赖 SDK |
| 加密 | Windows DPAPI | `ProtectedData`，CurrentUser 范围 |

第三方依赖只有 `Microsoft.Data.Sqlite` 一个；其余全部用框架内置。

## 3. 数据

### 3.1 位置

```
%LOCALAPPDATA%\Xiaxiang\
├─ data.db      主库
├─ avatars\     头像文件
└─ logs\        诊断日志（记忆整理失败时写）
```

可用环境变量 `XIAXIANG_DATA_DIR` 指向别的目录（测试与截图用，不碰真实数据）。

### 3.2 表

| 表 | 关键字段 | 用途 |
|---|---|---|
| `characters` | id, name, avatar_path, description, personality, scenario, first_mes, mes_example, raw_json | 角色卡 |
| `chats` | id, character_id, title, last_message_at | 一条对话 |
| `messages` | id, chat_id, role, content, parent_id, created_at, usage | 消息；`parent_id` 为分支预留，暂未使用 |
| `settings` | key, value | 全部设置（含加密后的 Key） |
| `worldbooks` | id, name, note | 世界书 |
| `world_entries` | id, book_id, keys, content, enabled, always, priority, **position** | 条目；`position` 0/1/2 对应三档插入位置 |
| `character_worldbooks` | character_id, book_id | 哪本书对哪个角色生效 |
| `memories` | id, character_id, **chat_id**, content, pinned, enabled, source, source_message_id | 记忆；`chat_id` 为空＝角色级 |
| `personas` | id, name, description, avatar_path, is_default | 用户自己的身份 |
| `assets` | id, kind, path, bytes | 资源登记 |

### 3.3 两个约定

- **Key 不存明文**：`settings` 里的 `api_key`、`provider_presets`、`memory_model_key` 都以 `dpapi:<base64>` 保存；旧明文在启动时自动迁移，迁移后做 `secure_delete` + `VACUUM` 清除残留页
- **整理进度按消息 id 记**：`memmark_id_{chatId}` 存「上次整理到哪条消息」，删消息后找不到就从零重来

## 4. 一次对话的数据流

```
用户输入
  ↓
MainWindow          （只负责界面）
  ↓
ChatEngine.BuildTurns
  ├─ TokenBudget        按实测 usage 算「几字一 token」
  ├─ WorldBookMatcher   关键字命中 → 拆成 system / character / chat 三段
  ├─ MemoryMatcher      置顶优先、时间倒序，填到 600 字
  └─ PromptBuilder      拼系统提示词 + 按预算截断历史
  ↓
LlmClient             流式请求 / 非流式请求
  ↓
ChatEngine.RunAsync   → ChatRun（成功 / 取消 / 报错）
  ↓
落库（messages）+ 用量（usage 列）
  ↓
TokenBudget.Observe   用真实 prompt_tokens 校准系数
```

### 提示词的分段

```
系统级世界书
角色卡 + 人设
【你记得的事】        ← 记忆
角色级世界书
—— 历史消息（按预算从新往旧取）
对话级世界书（作为末条 system）
```

## 5. 一次记忆整理的数据流

```
MemoryRunner           决定用哪个模型、要不要双脑、该不该触发
  ├─ 从 memmark 之后取增量消息（回看 2 条防切缝）
  ├─ 拼已绑定世界书内容（避免重复抽取）
  ↓
MemoryComposer
  ├─ 分批（>20 条时按 16 条切、重叠 2 条）
  ├─ 抽取（单阶段一次；双脑先抽后审）
  ├─ 解析 → 合并去重（文本归一化 + 二元组相似度 0.75）
  └─ 入库（同文本或高度相似则跳过）
```

整理有两种模式：

| 模式 | 调用次数 | 何时用 |
|---|---|---|
| 单阶段 | 1 | 手动整理（要召回） |
| 双脑：副脑抽取 → 前脑审核 | 2 | 只在自动整理且开关打开时（要干净） |

## 6. 预算

```
可用字数 = 上下文长度(token) × 实测系数
世界书  ≤ min(20%, 1200 字)
记忆    ≤ min(10%, 600 字)
历史    = 可用 - 系统提示 - 世界书 - 记忆
```

系数由 `usage.prompt_tokens` 反推，指数平滑（新样本占三成），只采信 1000 字以上的样本——短提示词里固定开销占比过高，会算歪。

## 7. 界面

一个窗口，四块：

```
┌ 标题列 · 设置 / 世界书 / 角色 ─────────────┐
├ 角色栏 ┬ 消息区 ──────────────┬ 人物设定 ┤
│        │                      │ 对话     │
│        │                      │ 设定     │
│        │                      │ 配置     │
│        │                      │ 记忆     │
│        ├ 输入框 ──────────────┤          │
└────────┴──────────────────────┴──────────┘
```

- 覆盖层（设置 / 世界书 / 移动对话）：全窗口遮罩 + 居中面板，`Panel.ZIndex=100`，`Esc` 关闭
- 全屏：`F11` 或双击标题列，铺满整块屏幕（含任务栏），与「最大化到工作区」区分
- 动画只动透明度和位移，不动宽高——后者触发布局，长列表会掉帧

## 8. 本地模型

端点在本机或内网时：

- 不校验、不发送 API Key
- 只填到端口时自动补 `/v1`
- 判定范围：`localhost`、`127.0.0.1`、`::1`、`192.168.*`、`10.*`、`172.16~31.*`、`*.local`

## 9. 刻意不做的事

| 不做 | 原因 |
|---|---|
| 云端同步 / 账号 | 数据留在本地是这个项目的前提 |
| 向量检索 | 记忆量级还小，全带更准更简单 |
| 扩展 / 插件 | 没有明确需求，先不开放接口 |
| 多句一答 | 靠提示词控制不稳定，已移除 |

## 10. 已知限制

- 消息列表没有虚拟化：几千条时界面会卡
- 上下文长度输入框没有上限提示
- 世界书 1200 字、记忆 600 字的上限写死在代码里
- 只有 Windows；界面层是 WPF，无法直接移植

## 11. 构建

```
cd chat-client
dotnet build -c Release
```

发布、安装包、以及三个分发包的区别见 `README.md` 与 `CONTRIBUTING.md`。
