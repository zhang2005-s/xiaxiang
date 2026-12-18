using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AiChatClient.Localization;

/// <summary>
/// 介面文字。只有兩種語言，所以不拉 resx，直接用一張表。
/// XAML 用索引器綁定：{Binding Source={x:Static loc:Loc.Instance}, Path=[Key]}；
/// 切換語言時 Indexer 會送出 PropertyChanged，所有綁定一起更新。
/// </summary>
public sealed partial class Loc : INotifyPropertyChanged
{
    public const string Simplified = "zh-Hans";
    public const string Traditional = "zh-Hant";
    public const string English = "en";

    /// <summary>系統語言不認識時用的語言。改這一行就能換預設。</summary>
    public const string Fallback = Simplified;

    public static Loc Instance { get; } = new();

    private static readonly Dictionary<string, (string Hans, string Hant)> Table = new()
    {
        // 標題列
        ["AppName"] = ("遐想", "遐想"),
        ["Preview"] = ("v0.1 预览", "v0.1 預覽"),
        ["Settings"] = ("⚙  设置", "⚙  設置"),
        ["ToggleSidebar"] = ("☰  角色", "☰  角色"),
        ["Close"] = ("✕  关闭", "✕  關閉"),
        ["CloseX"] = ("✕", "✕"),

        // 角色欄
        ["Characters"] = ("角色", "角色"),
        ["ImportCard"] = ("＋  导入角色卡", "＋  匯入角色卡"),
        ["NewChat"] = ("新对话", "新對話"),
        ["Pin"] = ("置顶", "置頂"),
        ["Unpin"] = ("取消置顶", "取消置頂"),
        ["Rename"] = ("重新命名", "重新命名"),
        ["ClearChat"] = ("清空这段对话", "清空這段對話"),
        ["DeleteCharacter"] = ("删除角色", "刪除角色"),
        ["RenameChat"] = ("重新命名对话", "重新命名對話"),
        ["DeleteChat"] = ("删除这条对话", "刪除這條對話"),

        // 對話區
        ["CharacterInfo"] = ("人物设定", "人物設定"),
        ["Stop"] = ("■  停止", "■  停止"),
        ["Send"] = ("送出", "送出"),
        ["RegenerateTail"] = ("↻  重新生成回复", "↻  重新生成回覆"),
        ["EditMessage"] = ("编辑这条", "編輯這條"),
        ["EditMessageTitle"] = ("编辑消息", "編輯訊息"),
        ["EditWillRegenerate"] = ("改完会删掉这条之后的对话，并重新生成回复。继续吗？", "改完會刪掉這條之後的對話，並重新生成回覆。繼續嗎？"),
        ["EditKeepNote"] = ("只改文字，不影响后面的对话。", "只改文字，不影響後面的對話。"),
        ["Copy"] = ("复制", "複製"),
        ["Regenerate"] = ("重新生成", "重新生成"),
        ["DeleteMessage"] = ("删除这条", "刪除這條"),
        ["BranchFromHere"] = ("从本条开分支对话", "從本條開分支對話"),
        ["Speak"] = ("朗读", "朗讀"),
        ["StopSpeak"] = ("停止朗读", "停止朗讀"),
        ["TtsSection"] = ("朗读", "朗讀"),
        ["TtsHint"] = ("用 Windows 自带的语音念出来，不联网、不需要金钥。", "用 Windows 自帶的語音念出來，不連網、不需要金鑰。"),
        ["TtsAuto"] = ("新回复自动朗读", "新回覆自動朗讀"),
        ["TtsRate"] = ("语速", "語速"),
        ["TtsRateHint"] = ("1.0 是正常速度；0.5 慢一半，2.0 快一倍", "1.0 是正常速度；0.5 慢一半，2.0 快一倍"),
        ["TtsVoice"] = ("音色", "音色"),
        ["TtsVoiceHint"] = ("列出的是这台电脑装好的语音；没装中文语音的话，中文会念得很怪。", "列出的是這台電腦裝好的語音；沒裝中文語音的話，中文會念得很怪。"),
        ["TtsSystemDefault"] = ("系统默认", "系統預設"),
        ["TtsUnavailable"] = ("这台电脑没有可用的语音引擎", "這台電腦沒有可用的語音引擎"),
        ["TtsEngine"] = ("朗读引擎", "朗讀引擎"),
        ["TtsEngineHint"] = ("三选一：系统自带的最省事；想要更好的音质，接 HTTP 端点或自己的命令行。", "三選一：系統自帶的最省事；想要更好的音質，接 HTTP 端點或自己的命令列。"),
        ["TtsHttpEndpointHint"] = ("OpenAI 相容的 /audio/speech。只填到主机也行，程序会自动补 /audio/speech。", "OpenAI 相容的 /audio/speech。只填到主機也行，程式會自動補 /audio/speech。"),
        ["TtsHttpVoice"] = ("音色名", "音色名"),
        ["TtsCliCommand"] = ("命令模板", "命令範本"),
        ["TtsCliHint"] = ("占位符：{text} 文字档路径、{out} 要写出的音档、{rate} 语速（如 +30%）、{pitch} 音调（如 -20Hz）。\n例（edge-tts）：edge-tts --voice zh-CN-XiaoxiaoNeural --file {text} --write-media {out} --rate={rate} --pitch={pitch}", "佔位符：{text} 文字檔路徑、{out} 要寫出的音檔、{rate} 語速（如 +30%）、{pitch} 音調（如 -20Hz）。\n例（edge-tts）：edge-tts --voice zh-CN-XiaoxiaoNeural --file {text} --write-media {out} --rate={rate} --pitch={pitch}"),
        ["ComposerNoModels"] = ("还没有模型清单，先在设置里点「取得模型清单」", "還沒有模型清單，先在設定裡點「取得模型清單」"),
        ["ComposerBack"] = ("返回", "返回"),
        ["MemoryPresetTitle"] = ("供应商预设", "供應商預設"),
        ["MemoryPresetHint"] = ("把副脑常用的组合存下来，下次一键套用。最多 7 个。", "把副腦常用的組合存下來，下次一鍵套用。最多 7 個。"),
        ["MemoryReasoningHint"] = ("整理记忆只是一次归纳，通常用不着深思考，选低档多半就够。", "整理記憶只是一次歸納，通常用不著深思考，選低檔多半就夠。"),
        ["MemoryFollowMain"] = ("跟随主对话", "跟隨主對話"),
        ["ReasoningLevel"] = ("推理等级", "推理等級"),
        ["ReasoningLevelHint"] = ("推理模型在「思考」上花多少算力。关 = 最省，高 = 想得最久。不认这个参数的接口会忽略。", "推理模型在「思考」上花多少算力。關 = 最省，高 = 想得最久。不認這個參數的介面會忽略。"),
        ["ReasoningOff"] = ("关", "關"),
        ["ReasoningLow"] = ("低", "低"),
        ["ReasoningMedium"] = ("中", "中"),
        ["ReasoningHigh"] = ("高", "高"),
        ["ExtraParams"] = ("额外请求参数", "額外請求參數"),
        ["ExtraParamsHint"] = ("一段 JSON，原样并进请求体。用来补不认识的厂商参数，比如 {\"thinking\":{\"type\":\"enabled\"}}。留空即不送。", "一段 JSON，原樣併進請求體。用來補不認識的廠商參數，比如 {\"thinking\":{\"type\":\"enabled\"}}。留空即不送。"),
        ["TtsFetching"] = ("正在取得音色清单，大约十几秒…", "正在取得音色清單，大約十幾秒…"),
        ["TtsFetchVoices"] = ("取得音色清单", "取得音色清單"),
        ["TtsPreview"] = ("试听", "試聽"),
        ["UsageSpeed"] = ("{0:0.0} tok/s", "{0:0.0} tok/s"),
        ["UsageCache"] = ("缓存命中 {0:0}%", "快取命中 {0:0}%"),
        ["UsageContext"] = ("上下文 {0:0}%", "上下文 {0:0}%"),
        ["UsageNoData"] = ("还没有用量数据", "還沒有用量數據"),
        ["TtsAutoEdgeTitle"] = ("检测到你装了 edge-tts。它的中文音色比系统语音自然得多，要用吗？", "檢測到你裝了 edge-tts。它的中文音色比系統語音自然得多，要用嗎？"),
        ["TtsAutoEdgeUse"] = ("用它", "用它"),
        ["TtsAutoEdgeNo"] = ("不用，保持系统语音", "不用，保持系統語音"),
        ["TtsPreviewText"] = ("这是一段试听。语速和音调都按你现在的设定。", "這是一段試聽。語速和音調都按你現在的設定。"),
        ["TtsVoicesFound"] = ("共 {0} 个音色，选一个就会自动改模板", "共 {0} 個音色，選一個就會自動改範本"),
        ["TtsVoicesFailed"] = ("没取到音色清单，检查模板里的程序路径", "沒取到音色清單，檢查範本裡的程式路徑"),
        // 記憶
        ["TabMemory"] = ("记忆", "記憶"),
        ["ComposeMemory"] = ("整理记忆", "整理記憶"),
        ["AutoMemory"] = ("自动整理", "自動整理"),
        ["AutoMemoryUnit"] = ("条消息一次", "條訊息一次"),
        ["NewMemory"] = ("新增", "新增"),
        ["PinMemory"] = ("置顶/取消", "置頂/取消"),
        ["MemoryScope"] = ("改作用域", "改作用域"),
        ["DeleteMemory"] = ("删除", "刪除"),
        ["MemoryEmpty"] = ("还没有记忆。聊一段之后按「整理记忆」，或者自己新增一条。",
                           "還沒有記憶。聊一段之後按「整理記憶」，或者自己新增一條。"),
        ["MemoryCount"] = ("共 {0} 条 · 每轮实际带 {1} 条（上限 600 字）", "共 {0} 條 · 每輪實際帶 {1} 條（上限 600 字）"),
        ["MemoryComposeTitle"] = ("确认整理", "確認整理"),
        ["MemoryComposeConfirm"] = ("会把最近 {0} 条消息送去模型抽记忆，会产生一次 API 调用。继续？",
                                    "會把最近 {0} 條訊息送去模型抽記憶，會產生一次 API 呼叫。繼續？"),
        ["MemoryComposing"] = ("正在整理…", "正在整理…"),
        ["MemoryComposed"] = ("整理完成：新增 {0} 条记忆。", "整理完成：新增 {0} 條記憶。"),
        ["MemoryNothing"] = ("模型没抽出可用的新条目。可以多聊几句再试。", "模型沒抽出可用的新條目。可以多聊幾句再試。"),
        ["MemoryFailed"] = ("整理失败：", "整理失敗："),
        ["MemoryNeedChat"] = ("先在左边选一条对话，再来整理。", "先在左邊選一條對話，再來整理。"),
        ["MemoryDeleteTitle"] = ("删除记忆", "刪除記憶"),
        ["MemoryDeleteConfirm"] = ("删除这条记忆？删掉之后角色就不记得了。", "刪除這條記憶？刪掉之後角色就不記得了。"),
        ["MemoryScopeNeedChat"] = ("这条对话还没开过，没法标成对话级。", "這條對話還沒開過，沒法標成對話級。"),
        ["ScopeCharacter"] = ("角色级", "角色級"),
        ["ScopeChat"] = ("仅这条对话", "僅這條對話"),
        ["DualBrainCostTitle"] = ("开启双脑？", "開啟雙腦？"),
        ["DualBrainCostWarn"] = ("开启后，每次自动整理记忆都会调用两次模型：一次抽取、一次审核。\n\n对话成本会明显提升（大约翻倍），确定开启吗？",
                                 "開啟後，每次自動整理記憶都會呼叫兩次模型：一次抽取、一次審核。\n\n對話成本會明顯提升（大約翻倍），確定開啟嗎？"),
        ["MemoryReviewed"] = ("抽取 {0} 条 → 通过 {1} 条 · {2}", "抽取 {0} 條 → 通過 {1} 條 · {2}"),
        ["MemoryExtractSection"] = ("记忆整理", "記憶整理"),
        ["MemoryExtractHint"] = ("自动整理记忆时，用哪个模型抽、抽完要不要审。", "自動整理記憶時，用哪個模型抽、抽完要不要審。"),
        ["MemoryLeaveBlankHint"] = ("端点与 Key 留空 = 跟主对话一样；本地模型填端点、Key 留空即可。",
                                     "API 位址與 Key 留空 = 跟主對話一樣；本地模型填位址、Key 留空即可。"),
        ["DualBrainCostNote"] = ("勾选后每次自动整理会调用两次模型（抽取 + 审核），成本约翻倍；不勾则只调用一次。",
                                  "勾選後每次自動整理會呼叫兩次模型（抽取 + 審核），成本約翻倍；不勾則只呼叫一次。"),
        ["DualBrain"] = ("用另一个模型抽记忆",
                         "用另一個模型抽記憶（填模型 ID，端點與 Key 跟主對話一樣）"),

        ["MemoryPinned"] = ("置顶", "置頂"),
        ["ExportMemory"] = ("导出", "匯出"),
        ["ImportMemory"] = ("导入", "匯入"),
        ["MemoryExportTitle"] = ("导出记忆", "匯出記憶"),
        ["MemoryImportTitle"] = ("导入记忆", "匯入記憶"),
        ["MemoryExportDone"] = ("已导出 {0} 条记忆。", "已匯出 {0} 條記憶。"),
        ["MemoryExportEmpty"] = ("这个角色还没有记忆，没什么可导出的。", "這個角色還沒有記憶，沒什麼可匯出的。"),
        ["MemoryImportDuplicate"] = ("有 {0} 条记忆已存在。\n\n[是] 仍然全部导入\n[否] 跳过重复的\n[取消] 什么都不做",
                                     "有 {0} 條記憶已存在。\n\n[是] 仍然全部匯入\n[否] 跳過重複的\n[取消] 什麼都不做"),
        ["MemoryImportDone"] = ("导入完成：新增 {0} 条，跳过 {1} 条。", "匯入完成：新增 {0} 條，跳過 {1} 條。"),
        ["MemoryImportDoneCapped"] = ("导入完成：新增 {0} 条，跳过 {1} 条。现在共 {2} 条，每轮最多带 {3} 条——把最重要的几条置顶，其余按时间取舍。",
                                      "匯入完成：新增 {0} 條，跳過 {1} 條。現在共 {2} 條，每輪最多帶 {3} 條——把最重要的幾條置頂，其餘按時間取捨。"),
        ["MemoryImportFailed"] = ("导入失败：", "匯入失敗："),
        ["MemoryImportOtherCharacter"] = ("这份记忆属于「{0}」，不是当前角色「{1}」。\n\n要照样导入吗？",
                                          "這份記憶屬於「{0}」，不是當前角色「{1}」。\n\n要照樣匯入嗎？"),
        // 世界書
        ["WorldBook"] = ("📖  世界书", "📖  世界書"),
        ["WorldBookTitle"] = ("世界书", "世界書"),
        ["Books"] = ("书", "書"),
        ["Add"] = ("＋ 新增", "＋ 新增"),
        ["Import"] = ("导入", "匯入"),
        ["BookName"] = ("书名", "書名"),
        ["SaveBookName"] = ("保存书名", "儲存書名"),
        ["DeleteBook"] = ("删除书", "刪除書"),
        ["EntryHint"] = ("条目：填关键字 + 内容，再按「保存条目」才会写入（只填关键字不会保存）",
                         "條目：填關鍵字 + 內容，再按「儲存條目」才會寫入（只填關鍵字不會儲存）"),
        ["Keywords"] = ("关键字", "關鍵字"),
        ["NewEntry"] = ("新建条目", "新建條目"),
        ["Content"] = ("内容", "內容"),
        ["InsertPosition"] = ("插入位置", "插入位置"),
        ["PositionSystem"] = ("系统级（最前）", "系統級（最前）"),
        ["PositionCharacter"] = ("角色级（中间）", "角色級（中間）"),
        ["PositionChat"] = ("对话级（最后）", "對話級（最後）"),
        ["AlwaysInject"] = ("无条件注入", "無條件注入"),
        ["SaveEntry"] = ("保存条目", "儲存條目"),
        ["DeleteEntry"] = ("删除条目", "刪除條目"),
        ["WorldBookConfigHint"] = ("勾选的书会按关键字命中注入提示词；一张卡不绑任何书，就是它自己的世界。",
                                   "勾選的書會按關鍵字命中注入提示詞；一張卡不綁任何書，就是它自己的世界。"),

        // 對話移動
        ["MoveChatMenu"] = ("移动到角色…", "移動到角色…"),
        ["MoveChatTitle"] = ("移动到角色", "移動到角色"),
        ["MoveChatHint"] = ("选一个角色，这条对话会挂到它下面；消息内容不会变。",
                            "選一個角色，這條對話會掛到它下面；訊息內容不會變。"),
        ["Move"] = ("移动", "移動"),

        // 側欄
        ["ImportChatLog"] = ("导入对话记录…", "匯入對話記錄…"),
        ["ClickAvatarHint"] = ("点一下换头像", "點一下換頭像"),
        ["Default"] = ("默认", "預設"),
        // 設置：分類
        ["SettingsTitle"] = ("设置", "設置"),
        ["ConnectModel"] = ("连接与模型", "連接與模型"),
        ["GenParams"] = ("生成参数", "生成參數"),
        ["RoleIdentity"] = ("角色与身份", "角色與身份"),
        ["Interface"] = ("界面", "界面"),

        // 設置：連接與模型
        ["Model"] = ("模型", "模型"),
        ["ModelHint"] = ("使用哪一个模型", "使用哪一個模型"),
        ["ApiKey"] = ("API Key", "API Key"),
        ["LocalOnly"] = ("只存在这台电脑", "只存在這台電腦"),
        ["ConnStatus"] = ("连接状态", "連接狀態"),
        ["TestConn"] = ("测试连接", "測試連接"),
        ["Untested"] = ("尚未测试", "尚未測試"),
        ["UntestedHint"] = ("填好金钥后按右边测试一次", "填好金鑰後按右邊測試一次"),
        ["Endpoint"] = ("API 地址", "API 位址"),
        ["EndpointHint"] = ("OpenAI 兼容的 base URL；本地模型填 http://localhost:11434/v1（Key 可留空）",
                            "OpenAI 相容的 base URL；本地模型填 http://localhost:11434/v1（Key 可留空）"),
        ["ModelId"] = ("模型 ID", "模型 ID"),
        ["ContextDetailHint"] = ("点开看上下文都花在哪", "點開看上下文都花在哪"),
        ["CtxSystem"] = ("系统提示词", "系統提示詞"),
        ["CtxWorld"] = ("世界书", "世界書"),
        ["CtxMemory"] = ("记忆", "記憶"),
        ["CtxHistory"] = ("对话消息", "對話訊息"),
        ["CtxNoData"] = ("还没发过消息，先聊一句才有数字。", "還沒發過訊息，先聊一句才有數字。"),
        ["CtxEstimated"] = ("总量取自接口回报，分项按字数估算。", "總量取自介面回報，分項按字數估算。"),
        ["ModelContextTitle"] = ("模型的上下文上限", "模型的上下文上限"),
        ["CapGuessedHint"] = ("上限是按型号估的，不对就点这里改", "上限是按型號估的，不對就點這裡改"),
        ["CapDefaultHint"] = ("上限用的是设置里的值，点这里改", "上限用的是設定裡的值，點這裡改"),
        ["SendWithDefault"] = ("先按默认值发送", "先按預設值傳送"),
        ["ModelContextQuestion"] = ("AI 大模型最高多少上下文长度？", "AI 大模型最高多少上下文長度？"),
        ["ModelContextOther"] = ("其他", "其他"),
        ["ModelContextAsk"] = ("{0} 最多能吃多少上下文？填 128 表示 128K；拿不准就留空，先按设置里的值算。", "{0} 最多能吃多少上下文？填 128 表示 128K；拿不準就留空，先按設定裡的值算。"),
        ["AddModel"] = ("添加模型", "新增模型"),
        ["AddModelHint"] = ("直接填端点上能用的模型名", "直接填端點上能用的模型名"),
        ["ModelIdHint"] = ("下面点一个就是实际送出的模型名。清单由端点提供，本地模型显示的就是它自己的名字。", "下面點一個就是實際送出的模型名。清單由端點提供，本地模型顯示的就是它自己的名字。"),

        // 設置：生成參數
        ["ContextLen"] = ("上下文长度", "上下文長度"),
        ["ContextLenHint"] = ("越大记得越多，也越花钱", "越大記得越多，也越花錢"),
        
        ["ContextWarnBig"] = ("上下文越大，每轮越慢也越贵", "上下文越大，每輪越慢也越貴"),
        ["ContextWarnClamp"] = ("超过上限，已改为 1000000", "超過上限，已改為 1000000"),
        ["MaxReply"] = ("最大回复长度", "最大回覆長度"),
        ["MaxReplyHint"] = ("单条回复的上限（token）", "單條回覆的上限（token）"),
        ["Stream"] = ("流式输出", "流式輸出"),
        ["StreamHint"] = ("逐字显示回复", "逐字顯示回覆"),
        ["Temperature"] = ("温度", "溫度"),
        ["TemperatureHint"] = ("越高越放飞，越低越稳定", "越高越放飛，越低越穩定"),

        // 設置：角色與身份
        ["YourName"] = ("你的名字", "你的名字"),
        ["YourNameHint"] = ("角色怎么称呼你", "角色怎麼稱呼你"),
        ["CardImport"] = ("角色卡", "角色卡"),
        ["CardImportButton"] = ("导入角色卡（PNG / JSON）", "匯入角色卡（PNG / JSON）"),
        ["CardImportHint"] = ("支持 V2 / V3 卡；导入后会切换到新角色。", "支援 V2 / V3 卡；匯入後會切換到新角色。"),

        // 語言
        ["Data"] = ("数据", "資料"),
        ["ExportSection"] = ("导出对话", "匯出對話"),
        ["ExportHint"] = ("纯文本 Markdown，看得懂也塞得进其他工具", "純文字 Markdown，看得懂也塞得進其他工具"),
        ["ExportThis"] = ("这条对话", "這條對話"),
        ["ExportAll"] = ("全部对话", "全部對話"),
        ["BackupSection"] = ("备份", "備份"),
        ["BackupHint"] = ("数据库与头像打包成一个 zip；换电脑或重装前先做这个", "資料庫與頭像打包成一個 zip；換電腦或重裝前先做這個"),
        ["BackupButton"] = ("备份整个数据", "備份整個資料"),
        ["OpenFolder"] = ("打开文件夹", "開啟資料夾"),
        ["RestoreSection"] = ("从备份还原", "從備份還原"),
        ["RestoreHint"] = ("选一个先前备份的 zip；还原前会自动把现在的数据再备份一份", "選一個先前備份的 zip；還原前會自動把現在的資料再備份一份"),
        ["RestoreButton"] = ("选择备份文件…", "選擇備份檔案…"),
        ["RestoreConfirm"] = ("还原会覆盖现在的所有角色与对话。\n还原前会自动备份现在这份，但还原本身不能撤销。\n\n继续？", "還原會覆蓋現在的所有角色與對話。\n還原前會自動備份現在這份，但還原本身不能撤銷。\n\n繼續？"),
        ["RestoreDone"] = ("还原完成。\n\n还原前的资料已备份到：\n", "還原完成。\n\n還原前的資料已備份到：\n"),
        ["RestoreTitle"] = ("从备份还原", "從備份還原"),
        ["RestoreNeedRestart"] = ("程式会重新启动以载入还原的资料。", "程式會重新啟動以載入還原的資料。"),        ["DataLocation"] = ("数据位置", "資料位置"),        ["CharPage"] = ("角色页", "角色頁"),
        ["OpenPage"] = ("整页", "整頁"),
        ["TabChats"] = ("对话", "對話"),
        ["TabSettings"] = ("设定", "設定"),
        ["TabConfig"] = ("配置", "配置"),
        ["TabIdentity"] = ("身份", "身份"),
        ["ContinueLast"] = ("继续上次", "繼續上次"),
        ["StartWithOpening"] = ("用这个开场白开始新对话", "用這個開場白開始新對話"),
        ["OpeningLabel"] = ("开场白", "開場白"),
        ["ChatsOfCard"] = ("这个角色的对话", "這個角色的對話"),
        ["EditInPanel"] = ("在右侧面板编辑", "在右側面板編輯"),
        ["ConfigEmpty"] = ("这张卡还没有可配置的东西。\n以后会放：模型覆写、世界书、Live2D 形象。", "這張卡還沒有可配置的東西。\n以後會放：模型覆寫、世界書、Live2D 形象。"),
        ["NoChats"] = ("还没有对话", "還沒有對話"),        ["Provider"] = ("服务商", "服務商"),
        ["ProviderHint"] = ("选一个，端点与模型会跟着换；不确定就选自定义自己填", "選一個，端點與模型會跟著換；不確定就選自訂自己填"),
        ["CustomProvider"] = ("自定义", "自訂"),
        ["FetchModels"] = ("取得模型清单", "取得模型清單"),
        ["FetchingModels"] = ("正在取得模型清单…", "正在取得模型清單…"),
        ["NoModels"] = ("端点没有回传任何模型", "端點沒有回傳任何模型"),
        ["FetchFailed"] = ("取得清单失败", "取得清單失敗"),
        ["ModelsFetched"] = ("取得 {0} 个模型", "取得 {0} 個模型"),        ["TopP"] = ("Top P（核采样）", "Top P（核取樣）"),
        ["TopPHint"] = ("越小越保守、越只挑最有把握的字；1 = 关闭", "越小越保守、越只挑最有把握的字；1 = 關閉"),
        ["FreqPenalty"] = ("频率惩罚", "頻率懲罰"),
        ["FreqPenaltyHint"] = ("压制重复用词（口头禅、语气词一直重复时调高）", "壓制重複用詞（口頭禪、語氣詞一直重複時調高）"),
        ["PresPenalty"] = ("存在惩罚", "存在懲罰"),
        ["PresPenaltyHint"] = ("已提过的话题少提一点，避免鬼打墙", "已提過的主題少提一點，避免鬼打牆"),
        ["StopWords"] = ("停止词", "停止詞"),
        ["StopWordsHint"] = ("一行一个；模型写到这里就停（留空 = 不限制）", "一行一個；模型寫到這裡就停（留空 = 不限制）"),
        ["Presets"] = ("预设", "預設"),
        ["PresetStable"] = ("稳定", "穩定"),
        ["PresetBalanced"] = ("平衡", "平衡"),
        ["PresetCreative"] = ("有创意", "有創意"),        ["Identities"] = ("身份", "身份"),
        ["AddIdentity"] = ("＋ 新增身份", "＋ 新增身份"),
        ["Identity"] = ("身份", "身份"),
        ["IdentityName"] = ("名字", "名字"),
        ["IdentityDesc"] = ("描述", "描述"),
        ["IdentityDescHint"] = ("你是谁、长什么样子、和角色是什么关系。会一起送进提示词。", "你是誰、長什麼樣子、和角色是什麼關係。會一起送進提示詞。"),
        ["IdentityDefault"] = ("设为默认身份", "設為預設身份"),
        ["IdentityWorld"] = ("绑定世界书", "綁定世界書"),
        ["IdentityWorldHint"] = ("世界书还没做，之后这里可以选一本。", "世界書還沒做，之後這裡可以選一本。"),
        ["DeleteIdentity"] = ("删除身份", "刪除身份"),
        ["DeleteIdentityConfirm"] = ("删除身份「{0}」？\n对话不会受影响。", "刪除身份「{0}」？\n對話不會受影響。"),        ["ChangeAvatar"] = ("换头像", "換頭像"),
        ["ChangeAvatarHint"] = ("点左边的圆圈选一张图", "點左邊的圓圈選一張圖"),        ["RestoreAvatar"] = ("恢复卡片原头像", "恢復卡片原頭像"),        ["PresetsTitle"] = ("供应商预设", "供應商預設"),
        ["PresetsHint"] = ("把调好的端点／Key／模型存下来，之后一键切回（最多 7 个）", "把調好的端點／Key／模型存下來，之後一鍵切回（最多 7 個）"),
        ["SavePreset"] = ("＋ 存为预设", "＋ 存為預設"),
        ["PresetName"] = ("预设名字", "預設名字"),
        ["PresetFull"] = ("最多只能存 7 个预设，先删一个再存。", "最多只能存 7 個預設，先刪一個再存。"),
        ["DeletePreset"] = ("删除预设", "刪除預設"),        ["Theme"] = ("主题", "主題"),
        ["ThemeHint"] = ("深色适合夜里，浅色适合白天。切换是即时的，不用重启。", "深色適合夜裡，淺色適合白天。切換是即時的，不用重啟。"),
        ["ThemeDark"] = ("深色", "深色"),
        ["ThemeLight"] = ("浅色", "淺色"),
        ["Language"] = ("语言", "語言"),
        ["LanguageHint"] = ("界面与回复使用的语言", "介面與回覆使用的語言"),
        ["Simplified"] = ("简体中文", "簡體中文"),
        ["Traditional"] = ("繁体中文", "繁體中文"),
        ["English"] = ("English", "English"),
        ["FollowSystem"] = ("跟随系统", "跟隨系統"),
        ["LanguageNote"] = ("语言会同时影响界面文字与角色的回复语言。", "語言會同時影響介面文字與角色的回覆語言。"),

        // 人物設定面板
        ["InfoTitle"] = ("人物设定", "人物設定"),
        ["Name"] = ("名字", "名字"),
        ["Description"] = ("角色描述", "角色描述"),
        ["Personality"] = ("性格", "性格"),
        ["Scenario"] = ("场景", "場景"),
        ["FirstMessage"] = ("开场白", "開場白"),
        ["Example"] = ("对话范例", "對話範例"),
        ["Tags"] = ("标签（逗号分隔）", "標籤（逗號分隔）"),
        ["Save"] = ("保存", "保存"),
        ["Saved"] = ("已保存", "已保存"),
        ["Cancel"] = ("取消", "取消"),
        ["Ok"] = ("确定", "確定"),

        // 提示與錯誤
        ["Stopped"] = ("（已停止）", "（已停止）"),
        ["CacheHit"] = ("快取命中", "快取命中"),
        ["ErrorPrefix"] = ("出错了：", "出錯了："),
        ["KeyFirst"] = ("先填入 API Key", "先填入 API Key"),
        ["KeyFirstHint"] = ("贴上金钥后按右边「测试连接」，亮绿灯就能开始聊", "貼上金鑰後按右邊「測試連接」，亮綠燈就能開始聊"),
        ["KeyMissing"] = ("还没填 API Key", "還沒填 API Key"),
        ["KeyMissingHint"] = ("贴上金钥后按「测试连接」，或填好再送出这一句", "貼上金鑰後按「測試連接」，或填好再送出這一句"),
        ["Testing"] = ("测试中…", "測試中…"),
        ["Connected"] = ("已连接", "已連接"),
        ["ConnectedWarn"] = ("已连接（有提醒）", "已連接（有提醒）"),
        ["ConnectFailed"] = ("连接失败", "連線失敗"),
        ["Timeout"] = ("连接超时", "連線逾時"),
        ["TimeoutHint"] = ("20 秒内没有回应，检查网络或端点", "20 秒內沒有回應，檢查網路或端點"),
        ["TestError"] = ("测试出错", "測試出錯"),
        ["NotTestedYet"] = ("尚未测试", "尚未測試"),
        ["SettingsChanged"] = ("设置改了，建议重测一次", "設置改了，建議重測一次"),
        ["TestingNow"] = ("正在连线 ", "正在連線 "),

        // 對話操作
        ["ConfirmDeleteMessage"] = ("删除这条消息？这一步不能复原。", "刪除這條訊息？這一步不能復原。"),
        ["DeleteMessageTitle"] = ("删除消息", "刪除訊息"),
        ["ConfirmClearChat"] = ("清空这个角色的这段对话？\n角色本身保留，这段对话不能复原。", "清空這個角色的這段對話？\n角色本身保留，這段對話不能復原。"),
        ["ClearChatTitle"] = ("清空对话", "清空對話"),
        ["ConfirmDeleteCharacter"] = ("删除角色？它的对话也会一起删掉，不能复原。", "刪除角色？它的對話也會一起刪掉，不能復原。"),
        ["ConfirmDeleteChat"] = ("删除这条对话？消息会一起删掉，不能复原。", "刪除這條對話？訊息會一起刪掉，不能復原。"),
        ["DeleteChatTitle"] = ("删除对话", "刪除對話"),
        ["RenamingChat"] = ("对话名称", "對話名稱"),
        ["CopyFailed"] = ("复制失败，剪贴板被其他程式占用", "複製失敗，剪貼簿被其他程式佔用"),
        ["EmptyField"] = ("（这张卡没有填）", "（這張卡沒有填）"),
        ["NameEmpty"] = ("名字不能空白", "名字不能空白"),
        ["ImportFailed"] = ("导入失败：", "匯入失敗："),
        ["Imported"] = ("已导入「", "已匯入「")
    };

    private string _language = Simplified;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Language
    {
        get => _language;
        set
        {
            if (value != Traditional && value != English)
            {
                value = Simplified;
            }

            if (_language == value)
            {
                return;
            }

            _language = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        }
    }

    public bool IsTraditional => _language == Traditional;

    public bool IsEnglish => _language == English;

    /// <summary>
    /// 按系統介面語言挑一個。中文認簡繁，其餘一律英文。
    /// 之後要加別的語言，改這裡和 Supported 就好。
    /// </summary>
    public static string DetectFromSystem()
    {
        var name = System.Globalization.CultureInfo.CurrentUICulture.Name;

        if (name.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            var traditional = name.Contains("TW", StringComparison.OrdinalIgnoreCase)
                || name.Contains("HK", StringComparison.OrdinalIgnoreCase)
                || name.Contains("MO", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Hant", StringComparison.OrdinalIgnoreCase);

            return traditional ? Traditional : Simplified;
        }

        return string.IsNullOrEmpty(name) ? Fallback : English;
    }

    /// <summary>XAML 用：{Binding Source={x:Static loc:Loc.Instance}, Path=[Key]}</summary>
    public string this[string key] => T(key);

    public string T(string key)
    {
        if (!Table.TryGetValue(key, out var entry))
        {
            return key;
        }

        if (_language == English)
        {
            return En.TryGetValue(key, out var english) ? english : entry.Hans;
        }

        return IsTraditional ? entry.Hant : entry.Hans;
    }

    /// <summary>取一段文字的簡繁版本，給程式碼裡拼出來的訊息用。</summary>
    public string Pick(string hans, string hant)
    {
        if (IsTraditional)
        {
            return hant;
        }

        if (_language == English)
        {
            return InlineEn.TryGetValue(hans, out var english) ? english : hans;
        }

        return hans;
    }
}
