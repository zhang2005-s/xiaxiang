# 参与开发

## 环境

Windows 10/11 x64，.NET 10 SDK。

## 构建

```
cd chat-client
dotnet build -c Release
```

发布成单文件、打安装包的完整命令见 README 的「从源码编译」。

## 代码结构

| 位置 | 职责 |
|---|---|
| `Data/Db.cs` | SQLite，所有 SQL 在这里 |
| `Services/ChatEngine.cs` | 一次对话：提示词组装、请求、落库 |
| `Services/MemoryRunner.cs` | 记忆整理的调度（选模型、门槛、单/双脑） |
| `Services/MemoryComposer.cs` | 抽取、审核、分批、去重 |
| `MainWindow.xaml.cs` | 界面；业务逻辑尽量别往这里加 |

## 约定

- 界面文字用简体，集中放在 `Localization/Loc.cs`，简繁成对
- 注释写「为什么这么做」，不写「这行在做什么」
- 提交信息：动词 + 对象，一行说完。例：`README: 补充系统需求`
- 改大文件时用唯一锚点整段替换，不要按行号切片（容易切坏，建议改完立刻重新编译）

## 提 PR 之前

- 能编译通过（0 错误）
- 说清楚改了什么、为什么改

## 贡献授权

提交 PR 即表示你同意：你的贡献以本项目的许可证（AGPL-3.0）授权，
并且你有权做出这个授权——代码是你自己写的，或者它的来源允许这样使用。

本项目不要求签署 CLA，也不需要版权转让。
