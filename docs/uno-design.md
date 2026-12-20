# DuChat 客户端设计

一套页面与交互覆盖 Android 手机、Windows 桌面和浏览器。参考 [Telegram 会话文件夹与归档](https://telegram.org/blog/folders)，保留 DuChat 的双气泡图形和账户体系。

## 布局

宽度达到 760 个逻辑像素时，标准模式左侧占窗口宽度的 22.5%，限制在 248 到 380 像素之间，显示会话列表，右侧是当前对话。窄屏在列表、会话之间前进和返回。标准模式使用 272 像素的左侧菜单，资料与设置使用 394 像素的居中弹窗，手机上改为全屏滚动页面。键盘和系统安全区由同一个外层容器处理。

- 列表顶部是主菜单、搜索和按需显示的横向文件夹。桌面端从主菜单进入联系人、建群或创建频道。窄屏会话列表右下角的铅笔打开联系人选择页，搜索和归档时隐藏。每行用头像、时间、预览和未读数区分会话，选中行用蓝色高亮。归档与全部会话分开。
- 经典主题的对话区采用黄绿渐变和手绘线条图案，自己的消息使用浅绿色，收到的消息使用白色。时间与编辑状态位于气泡内。深色模式单独设置背景、文字和高亮。图片按需下载。
- 右键、长按或聚焦气泡后按 Enter 打开操作。宽屏上使用鼠标位置附近的菜单，手机上单独展示操作页。引用和编辑状态放在输入栏上方，可随时取消。键盘输入、触控发送和失败重试共用一个发送流程。
- 资料、好友、频道、权限和设置分层展示。高影响操作需确认。界面只显示当前身份可用的操作，最终访问控制由服务器执行。

## 标准模式交互

| 入口 | 桌面 | 手机与窄窗口 |
| --- | --- | --- |
| 会话内搜索 | 左栏保留会话范围和日期，右侧定位消息 | 单栏搜索，选中结果回到对话 |
| 列表快捷操作 | 鼠标中键 | 左滑，长按可展开完整菜单 |
| 回复与回应 | 悬停按钮、双击和右键菜单 | 左滑回复、双击和长按菜单 |
| 输入区域 | 表情浮层，右键发送按钮可选无声发送 | 底部表情面板，长按发送按钮 |
| 外观与账号 | 资料二维码、独立界面缩放 | 适应安全区的全屏滚动页，窄屏忽略桌面缩放 |

会话日期由客户端将本地当天和次日零点分别换算为 UTC。服务端按左闭右开区间限制结果，仍检查成员身份。标为未读独立于单向递增的已读位置。私聊双方互相可见时才返回对方的已读位置。归档规则随账号保存，鼠标中键与左滑共用本地偏好。无声发送和手动未读等新增功能由 `/me` 的 `chatActions` 标记控制。

语音录制使用 Windows WaveIn、Android AudioRecord 或浏览器 MediaRecorder。三端发送单声道、16 kHz、16 位 PCM WAV，每条最长 60 秒。预览留在内存中，只有发送后才进入现有附件队列。服务端校验文件头、采样格式及长度后决定是否可在气泡里播放。播放时按需下载并计算波形。播放响应不带强制下载头。客户端已打开系统保存对话框时，用 `?download=false` 读取原始字节，校验长度再写入，避免下载工具重复接管。显式下载链接仍可用 `?download=true` 获取带文件名的下载响应。网页测试使用合成静音轨道，实体设备仍需核对录音授权、中断与扬声器输出。

私聊的历史清空和列表删除分开，群组与频道不开放双向历史清理。多账号切换、通话、视频分类、会话背景和贴纸的实现及实际限制见[第二轮差异评估](telegram-parity.md)。

## 资料和共享内容

- 主菜单资料卡与编辑页分开。私聊、群组和频道按类型显示不同标题。窗口宽度达到 1020 个逻辑像素时，当前聊天的资料和共享内容在 308 像素宽的右栏内切换。较窄的窗口使用弹窗或全屏页。聊天页的「…」与会话列表上下文菜单独立。
- 服务端通过 `/me` 的 `roomInfo` 标记声明支持新版资料。成员访问 `GET /api/chat/rooms/{room}/info` 时，按分类搜索的同一筛选规则汇总所有未删除消息。图片、视频、其他文件和语音相互排斥，带链接的消息可同时属于附件类别。共同群组仅包含双方当前已加入的群组，任一方向的屏蔽都会隐藏共同群组和简介。
- `privacy.shareBio` 缺失或关闭时不向他人展示简介。已开启时仅向已确认的联系人返回。删除联系人或撤回本人待处理的申请使用 `DELETE /api/chat/friends/{peer}`，不更改私聊成员或历史消息。收到的申请仍使用接受或拒绝操作。
- `Profiles.cs` 处理资料卡、共同群组和聊天操作。`RoomInfo.cs` 负责服务端可见范围和计数。`tests/profile_ui.cjs` 在隔离服务器上通过桌面与窄屏两种视口验证资料功能。

## 创建群组与频道

创建流程和频道目录的取舍见[界面差异评估](telegram-parity.md)。`SpaceCreation.cs` 的群名、头像与已选用户名只保存在当前创建流程内。头像和简介由 `/me` 的 `spaceProfiles` 标记启用。群组和频道复用原有创建接口，新字段与房间在同一事务中写入独立的 `chat_space_profiles` 表，旧房间不需要回填。频道修改资料时省略简介会保留旧值，显式传空字符串才清除。

`ChannelDirectory.cs` 在搜索和菜单中共用已加入频道与公开目录。目录只展示频道摘要，未加入的账号不获得消息读取权限。群头像通过成员校验，公开频道头像供同服已登录用户预览。已删除频道的头像与简介一并移除。

## 搜索和阅读

联系人和全局搜索共用账号解析与私聊入口。已登录用户通过 `/me` 的 `peopleSearch` 标记检测服务端支持，`GET /api/chat/people?q=...` 只精确匹配当前账号名，排除自己及双向屏蔽，仅返回用户名和显示名。已有联系人可在本地按显示名或账号筛选。点开时复用私聊或请求服务端按双方账号取得唯一房间。没有消息和本地草稿的私聊被排除在常规列表外。旧服务端仍可点完整账号尝试打开。


服务端通过 `/me` 的 `dialogTools` 标记声明支持跨会话分类搜索和输入状态。图片、视频、文件、链接、语音搜索均按当前成员身份过滤。搜索结果按消息时间倒序排列，每页最多 50 条。收藏来源仍要求限定房间。最近打开的搜索结果在本机按服务器与账号隔离，最多保留 12 个会话编号，不保存输入的关键词。退出登录会清除记录。

新进入会话时，客户端保留打开前的已读位置。超过一页时从该位置读取后续 50 条，用户可继续翻页或回到最新。分页中途不推进到末尾。相邻且间隔小于五分钟的同一发送者消息按天分组，未读线、被删除的消息和新引用会断开分组。媒体查看器按需读取当前条目，关闭后保留聊天位置。消息链接仅支持 HTTP 和 HTTPS，渲染时不请求第三方预览。

`Typing` 通过已验证身份的 SignalR 连接发送。服务端根据会话成员、禁言和屏蔽关系选择接收者。只向私聊、群聊和话题传递输入状态及发送者用户名，不保存草稿或输入记录。客户端停止输入约 3 秒后取消提示，接收方在约 5 秒未收到更新时主动清除。

## 数据

收藏入口独立于会话列表。服务端仍返回用户的收藏房间，客户端仅在绘制各类会话列表和编辑文件夹时排除它。转发到私人收藏的消息保留原会话和序号，普通转发不暴露这些信息。新服务端通过 `/me` 的 `messageLibrary` 声明支持这一组功能。旧服务端仍支持打开个人收藏与基本搜索。

回应以房间、消息序号、账号为唯一键。历史查询批量返回本页回应的计数和当前账号是否参与，不返回其他人的账号。写入回应更新房间修订号并沿用 SignalR 通知，不改变消息排序或未读数。

浏览器沿用同源 Cookie。桌面与手机保存受平台保护的会话，按服务与用户隔离缓存和待发队列。HTTP 是消息事实来源，SignalR 事件触发补齐，连接恢复后重新读取状态。客户端发送和附件上传各有唯一标识，重试保持原标识。切换会话或账号后丢弃已过期的界面刷新结果。

## 客户端代码导航

[DuChat.Client](../src/DuChat.Client) 使用 Uno 单项目。根目录的 [App.xaml.cs](../src/DuChat.Client/App.xaml.cs) 创建窗口，[MainPage.xaml](../src/DuChat.Client/MainPage.xaml) 定义侧栏、会话区、资料栏和遮罩层，[MainPage.xaml.cs](../src/DuChat.Client/MainPage.xaml.cs) 负责启动、生命周期和通用异常提示。全局引用放在 `GlobalUsings.cs`。

各功能的页面代码仍是 `DuChat.Client.MainPage` 的分部类，共用 XAML 控件和页面状态。目录用于定位职责，编译时仍属于同一个页面。项目自动收集 C# 文件，无须逐个加入项目文件。

| 路径 | 主要职责和入口 |
| --- | --- |
| [Shell](../src/DuChat.Client/Shell) | `Layout.cs` 控制宽窄屏和缩放，`Navigation.cs` 处理返回、键盘和深链接，`MainMenu.cs` 绘制主菜单，`Synchronization.cs` 连接 SignalR 并合并刷新，`Notifications.cs` 更新提示及未读计数。 |
| [UI](../src/DuChat.Client/UI) | 调色板、主题、壁纸绘制、通用控件和弹层。设置页专用控件留在设置目录。 |
| [Features/Accounts](../src/DuChat.Client/Features/Accounts) | `Login.cs` 负责登录表单，`Session.cs` 恢复和重置当前账号，`AccountSessions.cs` 管理账号切换。 |
| [Features/Chats](../src/DuChat.Client/Features/Chats) | `Rooms.cs` 提供会话入口和展示信息，`ChatList.cs` 绘制列表与筛选，另有快捷操作、静音、清空记录和独立壁纸。 |
| [Features/Conversation](../src/DuChat.Client/Features/Conversation) | `Conversation.cs` 打开会话与评论，`MessageHistory.cs` 加载和标记已读，`ConversationView.cs` 创建会话容器与标题栏。时间线、气泡、正文、消息操作、多选及输入提示各自独立。 |
| [Features/Composer](../src/DuChat.Client/Features/Composer) | `Composer.cs` 管理输入框和草稿，`Outbox.cs` 负责发送、持久化与重试，`Attachments.cs` 处理选取、拖放和下载。表情、贴纸、语音消息也在这里。 |
| [Features/Media](../src/DuChat.Client/Features/Media) | 缩略图、头像加载和通话入口。浏览器通话页面在 `Platforms/WebAssembly/wwwroot`。 |
| [Features/MediaViewer](../src/DuChat.Client/Features/MediaViewer) | 独立窗口、移动端全屏层、媒体浏览、缩放、播放及操作栏。 |
| [Features/Search](../src/DuChat.Client/Features/Search) | 搜索面板与最近记录、会话内搜索、日期筛选、共享媒体和收藏来源。 |
| [Features/Community](../src/DuChat.Client/Features/Community) | 联系人和资料、群成员、群组与频道创建、频道目录和管理员操作。 |
| [Features/Settings](../src/DuChat.Client/Features/Settings) | 从 `Settings.cs` 进入账号、隐私、通知、文件夹、外观、壁纸、聊天和高级设置。 |
| [Features/Personal](../src/DuChat.Client/Features/Personal) | 个人模式入口、发现配对、设备列表、对话和传输界面。原生平台使用 [DuChat.Personal](../src/DuChat.Personal) 的通信实现。 |
| [Services](../src/DuChat.Client/Services) | `ChatApi.cs` 管理网络连接和会话凭据，`Wire.cs` 读写 JSON，`HistoryCache.cs` 管理本机离线历史，`Device.cs` 提供设备存储，`TextCatalog.cs` 加载语言资源。 |
| [Platforms](../src/DuChat.Client/Platforms) | 各平台的启动入口、系统返回、文件操作、录音、推送和浏览器互操作。 |

### 常用调用路径

- 启动标准模式时，`Boot` 调用 `ResumeStandard`，登录成功后由 `Enter` 载入账号状态并启动 `StartSynchronization`。来自旧账号的回调会先检查连接身份。
- 收到变更后，`Signal` 合并事件，`Refresh` 核对会话和权限，必要时调用 `Fetch`。消息按 `DrawMessages`、`Bubble`、`LinkText` 的顺序生成时间线、气泡和正文。
- 发送时，`SendMessage` 将内容写入待发队列，`Drain` 负责投递和重试。原生端的最近历史由 `HistoryCache` 按账号保存，和待发队列分开管理。

## 头像裁切

[AvatarCrop](../src/DuChat.Client/Features/AvatarCrop) 供个人资料、创建和管理群组及频道共用。参考 [Telegram Desktop 的选图流程](https://github.com/telegramdesktop/tdesktop/blob/dev/Telegram/SourceFiles/editor/photo_editor_layer_widget.cpp)，初始选区取短边居中的正方形。圆形蒙版只作显示预览，图片保留四角。桌面端支持拖动、四角调整、滚轮、方向键、Enter 确认和 Esc 取消。Android 和窄屏可在固定圆框下移动图片、双指缩放。各端均可旋转、水平翻转或重置。

- 原图上限 32 MiB，支持 PNG、JPEG、WebP，最长边 16384 像素，原图最多 6400 万像素。按解码器能力降采样，解码后最多 3200 万像素。不能在解码时降采样的超大 PNG 可能需要先手动缩小。
- SkiaSharp 处理 EXIF 方向，最多将长边 1440 像素的预览交给本地编辑页。返回的是变换参数与选区坐标。客户端校验边界后从解码图生成最大 800 × 800 的正方形，保留小图尺寸，含透明通道时使用 PNG，否则使用 JPEG。超出 1 MiB 时缩小重编码。
- 取消或切换账号不提交原图。创建群组、频道时裁切结果随表单提交，现有头像在确认后上传。服务端限制、贴纸和普通附件上限不变。运行 `python tests/avatar_ui.py` 验证大图、取消、触摸操作、频道创建和个人头像。

## 统一媒体查看器

[Features/MediaViewer](../src/DuChat.Client/Features/MediaViewer) 在 Windows、Android 和浏览器中复用同一套布局、手势和播放逻辑。聊天气泡按当前加载的消息顺序浏览图片、GIF 和视频。分类搜索和共享媒体只切换本页匹配项，头像单独查看。使用房间 ID 与消息序号定位条目，后台刷新替换 JSON 对象后仍能打开原消息。

- `MediaViewer.cs` 复用当前账号的附件请求和证书校验。快速切换会取消旧请求，并用加载序号阻止过期结果覆盖新内容。图片解码前检查 3200 万像素上限，单个附件仍限 5 MiB。
- `MediaSurface.cs` 负责窗口及消息通信。桌面端在主窗口所在显示器创建独立窗口，首次全屏，窗口化后按工作区保存大小和相对位置。Android 在应用的安全区内使用同一层查看器，系统返回键关闭，进入后台暂停视频。网页使用隔离的 iframe。
- `viewer.html`、`viewer.css` 和 `viewer.js` 随客户端内嵌。视频、桌面和网页端图片分块传递并在本地解码，页面不接收登录 Cookie、私有证书或附件访问凭证。切换和关闭时释放对象 URL。保存、定位和转发针对当前条目执行。通话仍保留原来的 WebRTC 路径。
- Windows 需安装 WebView2 Runtime，Android 使用系统 WebView。视频支持范围取决于系统解码器。遇到不支持的格式，可下载原文件。移动端若限制自动播放，点中央播放按钮即可。

### Android 图片预览

打开图片时先显示当前已解码的缩略图，查看器初始化与缺失原图的下载并行。原图完成加载后再替换缩略图。Android 用系统 WebView 加载同一份内嵌查看器，禁用网络、文件和内容提供程序访问。`MediaSurface.Android.cs` 只把当前图片的临时地址映射到内存流，切换或关闭即失效。视频保留原有分块与播放流程，头像裁切继续使用独立页面。

`PreviewCache` 在 Android 上合并相同路径的下载，最多保留 48 个条目和 12 MiB 的压缩原图，按最近使用顺序淘汰，不写入磁盘。头像缓存键包含版本号。切换聊天、清理缓存、切换账号或进入个人模式时释放原图，消息删除后移除对应条目。关闭查看器不会取消缩略图仍在等待的共用下载。用 `dotnet run --project tests/DuChat.Media.Tests` 验证取消、淘汰、失效与重试。

## 设置和遮罩

标准模式的设置面板宽 394 个逻辑像素，高度最多 754。可用宽度小于 600 或高度小于 480 时切换为全屏。设置首页会在窗口跨过桌面缩放阈值时重新排列，手机端不展示桌面缩放。顶栏固定，内容独立滚动。

`Scrim` 是与面板同级的 `Border`，通过 `Tapped` 关闭弹层，不使用按钮悬停或按压样式。设置、侧栏和上下文菜单分别指定自己的遮罩颜色。`tests/settings_ui.cjs` 对比指针移出和按下前后同一块区域的截图，并检查松开后弹层已关闭。

`SettingsControls.cs` 提供分组、开关和账号设置写入逻辑。`AdvancedSettings.cs` 管理缓存、下载策略、节能选项和播放设备。图片缓存失效时递增版本号，避免旧请求在清理后重新填充缓存。语音播放音量只影响播放副本。Windows 按设备名解析当前音频设备序号，设备消失后回退到系统默认设备。

## 主题和本地化

`Themes.cs` 为每套主题提供日间与夜间颜色，`Palette.cs` 合并本机的强调色与背景覆盖项，`ChatWallpaper.cs` 用 SkiaSharp 绘制复用的图案，`Appearance.cs` 和 `ChatSettings.cs` 提供三端共用的预览和切换界面。界面字体 DuChat Sans 在 Noto Sans SC 中补入 [Noto Emoji](https://github.com/google/fonts/tree/main/ofl/notoemoji) 的单码位字形。两个 OFL 授权文件随字体一起提供。更新字体时可用 `tools/build_chat_font.py` 重新生成，正常构建无需 Python。语言选择与外观配置独立。明暗模式切换时保留原来的输入内容。

`Localization/*.json` 作为程序集资源打包。界面通过 `TextCatalog.T` 按键读取，缺少条目时回退到简体中文。新增语言时在 `Services/TextCatalog.cs` 添加显示名及区域匹配，在 `tests/localization.py` 注册资源名并检查键集合。权限、通知和文件夹的选项顺序与后端字段对应，使用半角逗号分隔。

## 同步与存储

来自 SignalR 的事件合并后重读服务器状态，断线重连和恢复前台时再核对。切换聊天会使前一个历史请求失效。打开置顶消息或搜索结果不会把后续内容标为已读。发送前持久化正文、附件和请求 ID，若服务器已保存但客户端丢失响应，用原 ID 重试。权限等不可重试错误在气泡上提供重试或移除操作。

在 Windows 和 Android 上，已登录时可在网络中断后查看和搜索本机缓存。最多保留 24 个打开过的会话，每个保留最新 50 条。首次进入应用仍需向服务端验证身份。Web 使用同源 HttpOnly 会话 Cookie，在 IndexedDB 中保存本地偏好及待发队列。用户退出登录后清除其队列和原生端历史缓存。应用切换账号后，旧标签页携带的账号标识与当前 Cookie 不匹配时，服务器拒绝操作。

## 标准模式的历史与实时状态

- `/me.extendedChat` 标识扩展功能。服务启动时补充 `chat_members.mute_until`、`cleared_to`、`removed` 和 `chat_accounts.last_seen`。旧视频的识别完成后在 `chat_upgrades` 中记录 `video-v1`，重启不重复扫描。
- 用户确认清空时，客户端先等待 5 秒供撤销。服务端按指定的消息序号推进可见边界。清空期间收到的新消息应保持可读。消息查询、搜索、媒体计数、转发和直接附件读取都需遵循成员的可见范围。
- 通话信令保存在服务器进程内，重启会结束当前信令会话。未接听或参与端失联超过 1 分钟会过期，单次最长 4 小时。网页播放器使用一分钟内有效的一次性播放凭证。不要转发带有凭证的页面地址或将其记入日志。

## 发布核对

- Web、Windows 和 Android 各自使用真实账号访问相同的 API。正式项目不含自动登录、固定测试群或模拟消息。
- 运行 `tests/smoke.py`、`tests/extended.py`、`tests/web_ui.py` 和 `tests/live_ui.py`。Android 还需检查软键盘、系统返回、旋转、选择文件和推送唤醒。Windows 需检查宽度切换、窗口恢复和文件对话框。
- 上架前使用自己的签名与推送配置复测。推送权限、设备厂商后台策略和浏览器通知权限均会影响后台收信。
