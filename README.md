# DuChat

DuChat 是可自托管的即时通讯应用。[共享客户端](src/DuChat.Client) 基于 Uno Platform 7.0 和 .NET 11，Windows、Android 和 WebAssembly 共用 XAML 页面、C# 控件和消息逻辑。服务端沿用 ASP.NET Core 10，使用 HTTP 读写消息、SignalR 同步在线设备。

- 邀请码注册、登录、资料、账号安全、设备撤销、屏蔽和好友申请。
- 私聊、群组、群话题、群管理、频道订阅、管理员权限、讨论组和帖子评论。
- 回复、转发、收藏、搜索、编辑、删除、置顶、图片与文件。每条消息可有一个非空附件，上限 5 MiB。
- 文件夹、归档、静音、简体中文、繁体中文、英语、日语、西班牙语，以及五套明暗主题、强调色和聊天背景。

见[界面设计与迁移说明](docs/uno-design.md)。旧 Angular 和 Kotlin 客户端保留用于回归与回退。

## 个人模式与标准模式

**只在自己的电脑和手机之间传文件、文字时，可以直接运行 Windows 或 Android 客户端，不必启动服务器。** 在登录页或左上角菜单选择「个人模式」。将两台设备连接同一局域网，都打开「配对新设备」，在其中一台选择另一台，逐字核对两边的配对码后分别确认。多台设备按需两两配对。

接收文件前可以确认或拒绝。Windows 接收到用户目录下的 `Downloads/DuChat`，Android 使用系统文件选择器。发送端保留原文件，文件不经过服务器。两端保持应用运行时支持断线续传。普通文本和文件记录最多保留 7 天、共 200 条。详见[个人模式使用指南](docs/personal.md)。

标准模式继续支持账号、好友、群组、频道和网页。点击个人模式设备列表底部的「标准模式」可返回。网页端仅支持标准模式。

## 外观与语言

登录页底部可直接选择语言或主题。登录后点击左上角菜单中的「外观与语言」，也可以从「设置」进入。晴空、松林、鸢尾、玫瑰和深海均支持浅色、深色和跟随系统。选择预设会恢复该套配色，之后可以单独调整强调色、浅色与深色聊天背景、背景图案。「恢复默认外观」保留语言选择。

界面语言默认沿用旧版中英文偏好，新安装默认简体中文。可选择跟随系统语言，无法匹配时使用英文。偏好保存在当前设备或浏览器中，聊天内容、联系人和自定义文件夹名称保持原文。系统推送沿用服务端支持的语言。

## 标准模式服务端启动

需要 PowerShell 7.2+、.NET 11 SDK、ASP.NET Core 10 运行时。安装 .NET Android 工作负载以便还原多目标客户端。首次使用先安装工作负载，此后正常运行启动脚本即可。

```powershell
dotnet workload install wasm-tools android
pwsh -File ./start.ps1
```

脚本将网页发布到 `data/web/wwwroot`，将服务器发布到 `data/server`，只监听本机。打开 [DuChat](http://127.0.0.1:5190/chat)，使用终端显示的邀请码注册。另一个账号请使用独立浏览器配置文件或隐私窗口。已有账号可直接登录。账号、聊天记录和附件仍在 `data/chat.db`，会话密钥仍在 `data/keys`。请限制这些目录的访问权限。

- 按 Ctrl+C 停止。重新构建前先停止正在使用同一发布目录的实例。仅重启可加 `-SkipBuild`。端口冲突可加 `-Port 5191`。同一 SQLite 数据库请只运行一个实例。
- 启动时默认生成新邀请码。若要保持不变，请事先设置 `Chat__Invite`。勿将控制台输出或邀请码提交到仓库。
- 回退网页使用 `pwsh -File ./start.ps1 -LegacyWeb`，需要 Node.js 24 和 npm。旧版 Android 项目在 `src/DuChat.Android`。

## Windows 与 Android

先启动服务。在原生客户端输入服务器根地址，例如 `http://127.0.0.1:5190`。远程服务器使用 HTTPS，网页自动连接同源服务。

```powershell
# Windows x64，自包含
dotnet publish src/DuChat.Client -c Release -f net11.0-desktop -r win-x64 --self-contained true -p:PublishTrimmed=false -o data/windows
./data/windows/DuChat.Client.exe

# Android 8.0+，使用 JDK 21 和匹配工作负载的 Android SDK
dotnet build src/DuChat.Client -c Debug -f net11.0-android -p:EmbedAssembliesIntoApk=true -p:AndroidSdkDirectory=$env:ANDROID_HOME -p:JavaSdkDirectory=$env:JAVA_HOME
adb devices
# 以下示例将指定的模拟器连接到本机服务，请按实际设备名替换
adb -s emulator-5554 reverse tcp:5190 tcp:5190
adb -s emulator-5554 install -r src/DuChat.Client/bin/Debug/net11.0-android/dev.duchat.client-Signed.apk
```

包名 `dev.duchat.client` 与旧客户端分开，可并存。新版需要重新登录。服务端保存的记录和设置继续可用。旧包内的设备凭据、草稿与未发送附件不会自动迁移，卸载前请确认已发出。

## 手动部署

```sh
dotnet publish src/DuChat.Client -c Release -f net11.0-browserwasm -o data/web
dotnet publish src/DuChat.Server -c Release -o data/server
```

设置下表中的环境变量后执行 `dotnet data/server/DuChat.Server.dll`。仅将 `wwwroot` 作为公开静态目录，数据库、密钥和服务器文件应在其外部。反向代理需要保留原始 Host、协议与 WebSocket 升级头。浏览器要求应用、API 和 `/hubs/chat` 使用同一源及根路径。

| 环境变量 | 说明 |
| --- | --- |
| `Chat__Url` | 默认 `http://127.0.0.1:5190`。远程使用时请配置 HTTPS。 |
| `Chat__Invite` | 注册邀请码，使用至少 24 个字符的随机值。 |
| `Chat__Client` | 指向 `data/web/wwwroot`。 |
| `Chat__Keys` | 私有密钥目录，放在静态资源目录之外。 |
| `ChatDatabase__Provider` | `Sqlite` 或 `MySql`。直接启动服务时默认 MySQL。 |
| `ConnectionStrings__Chat` | SQLite 使用 `Data Source=/absolute/path/chat.db`。MySQL 8.4 需要预先建库并授权建表、修改表结构和读写。 |

切换数据库不会迁移历史。Web Push 使用 HTTPS 或受信任的本机来源，联系地址由 `ChatPush__Subject` 配置。要使用 Android 云推送，请为 `dev.duchat.client` 在 Firebase 中注册应用，将配置放在 `src/DuChat.Client/google-services.json`，并为服务器设置相同的 `ChatFcm__ProjectId` 和 Google 应用默认凭据。未配置 Firebase 时仍可使用前台聊天。请勿提交任何本机凭据。

## 回归测试

发布网页和服务端后，在仓库根目录执行。测试使用临时数据库、随机端口和一次性账号，不会写入日常聊天数据库。

```powershell
# Python 3.10+，仅依赖标准库
dotnet run --project tests/DuChat.Personal.Tests -c Release
python tests/localization.py
python tests/smoke.py

# 可选，需 Node.js、Chrome 和 Playwright
npm install --prefix data/ui-tests playwright --no-audit --no-fund
$env:NODE_PATH = (Resolve-Path data/ui-tests/node_modules).Path
python tests/web_ui.py
```

服务端测试覆盖身份校验、权限、消息、附件、群组、频道、讨论和重启持久化。网页测试以 1152 × 760 的逻辑视口操作实际 Skia 画布，验证登录、已读、实时收信、丢失响应后的自动重试和消息去重。界面布局变更后，应一并复核测试点击位置。
