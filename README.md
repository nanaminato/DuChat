# DuChat

DuChat 是可自托管的即时通讯应用。网页端和 Android 客户端共用一个 ASP.NET Core 服务，使用 HTTP 读写消息，通过 SignalR 通知在线设备同步。

- 支持邀请码注册、账号与设备管理、好友申请、屏蔽、私聊、群聊、群话题、频道和评论。
- 支持回复、转发、收藏、搜索、编辑、删除、置顶、图片和文件。单个附件至多 5 MiB。
- 网页和 Android 均提供简体中文、英文以及浅色和深色主题。

## 本机启动

安装 .NET 10 SDK（或已安装 .NET 10 运行时的更新 SDK）、Node.js 24 LTS、npm 和 PowerShell 7.2+。在仓库根目录执行

```powershell
pwsh -File ./start.ps1
```

首次运行会安装前端依赖、构建两端并启动本地服务。打开 [DuChat](http://127.0.0.1:5190/chat)，点击注册并使用终端中本次生成的邀请码。可在另一个浏览器隐私窗口注册第二个账号，点击新建会话并输入对方账号。

按 Ctrl+C 停止。每次启动都会更换邀请码，已注册账号不受影响。端口冲突时可用 `-Port 5191`。如果代码没有变化，可用 `-SkipBuild`。更新前端锁文件后应重新执行 `npm --prefix src/DuChat.Web ci`。

启动脚本仅监听本机，使用单实例 SQLite。账号、消息和附件保存在 `data/chat.db`，会话及推送密钥保存在 `data/keys/`。请限制该目录的访问权限，备份时先停止服务。请为 DuChat 配置独立的空数据库和密钥目录。

## 手动配置

在没有 PowerShell 的环境中，先从仓库根目录运行以下命令。

```sh
npm --prefix src/DuChat.Web ci
npm --prefix src/DuChat.Web run build
dotnet build DuChat.slnx
```

设置下表中的环境变量后执行 `dotnet run --no-build --project src/DuChat.Server`。使用绝对路径，确保数据库父目录已存在。

| 环境变量 | 说明 |
| --- | --- |
| `Chat__Url` | 默认 `http://127.0.0.1:5190`。远程使用时请配置 HTTPS。 |
| `Chat__Invite` | 注册邀请码，使用至少 24 个字符的随机值。 |
| `Chat__Client` | 指向 `src/DuChat.Web/dist/duchat-web/browser`。 |
| `Chat__Keys` | 私有密钥目录，放在静态资源目录之外。 |
| `ChatDatabase__Provider` | `Sqlite` 或 `MySql`。直接启动服务时默认 MySQL。 |
| `ConnectionStrings__Chat` | SQLite 使用 `Data Source=/absolute/path/chat.db`。MySQL 8.4 需要预先建库并授权建表、修改表结构和读写。 |

切换数据库不会迁移历史。Web Push 可通过 `ChatPush__Subject` 配置联系地址。启用 Android 云推送时，需为 `dev.duchat.chat` 配置 Firebase，将客户端配置放入 `src/DuChat.Android/app/google-services.json`，在服务端设置 `ChatFcm__ProjectId` 和 Google 应用默认凭据。请勿提交本地凭据或密钥。

## Android

用 Android Studio 打开 `src/DuChat.Android`。命令行构建使用 JDK 21 和 Android SDK 36，最低支持 Android 8.0。

```powershell
./src/DuChat.Android/gradlew.bat -p src/DuChat.Android :app:testDebugUnitTest :app:assembleDebug
adb reverse tcp:5190 tcp:5190
adb install -r src/DuChat.Android/app/build/outputs/apk/debug/app-debug.apk
```

使用上述 USB 端口转发时，调试版可直接连接 `http://127.0.0.1:5190`。在网页端注册账号后登录即可。

## 回归测试

构建网页和 Debug 版服务端后，运行 `python tests/smoke.py`（Python 3.10+，仅使用标准库）。测试会在临时目录和随机本地端口启动服务，用三个账号验证收发、权限、附件和频道讨论，再重启验证持久化。Android 单元测试命令见上文。
