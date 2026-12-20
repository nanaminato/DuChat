# DuChat · Uno 三端验证

2026-12-20。范围是聊天页面和跨端交互。保留原有 Angular、Kotlin 和 ASP.NET Core 项目，主解决方案不引入 Uno 工作负载。

## 先看结果

[打开运行中的原型](http://127.0.0.1:5297/) · [本机离线对比页](../../data/uno-proof/DuChat-comparison.html) · [Windows](../../data/uno-proof/win-final.png) · [Android](../../data/uno-proof/mobile-final.png) · [网页](../../data/uno-proof/web.png)

对比页和原始截图位于本机 Git 忽略的 `data/uno-proof`。Windows 由 Uno RenderTargetBitmap 导出应用内容区，Android 由 adb 抓取虚拟设备屏幕，网页由 Chrome 无头模式截图。所有账号、海报和聊天内容均为演示数据。

## 共用界面

[MainPage.xaml](DuChat.Probe/MainPage.xaml) 定义页面和布局，[MainPage.xaml.cs](DuChat.Probe/MainPage.xaml.cs) 生成列表、气泡和图片卡片，并处理会话切换、草稿、分页、发送、同步。窗口宽度低于 740 个逻辑像素时切换到单栏。三个编译目标都使用这两个文件。只在平台入口处理应用启动、Windows 初始窗口大小、Web 字体预加载、Android 本地网络配置和 Windows 测试截图。

| 测试项 | 结果及边界 |
| --- | --- |
| Windows | .NET 11 Release，Uno Skia Desktop 的 Win32 后端，内容区 1174 × 821。已验证窗口启动和接收。 |
| Android | API 36 x86_64 手机模拟器，1080 × 2400，Debug。能打开键盘和发送英文。使用 Uno Toolkit SafeArea 后，标题和输入栏均在可见区内。未用实体设备，未测试中文输入法候选词。 |
| Web | Chrome，Release WebAssembly，1174 × 821 双栏和 390 × 844 单栏。已验证中文文本输入与回读。针对冷启动中文空白，为控件显式指定打包字体并预加载。 |
| 跨端收发 | 通过原有 DuChat.Server 的真实登录和消息 API。网页发送第 7 条中文，Android 回发第 8 条 Android OK。三端均显示两条消息。三个客户端共用 demo 账号。 |
| 历史消息 | 临时 SQLite 批量写入 10,000 条长短不同的消息。Chrome 打开「旧时光」，从 9951–10000 翻至 9901–9950，逐条验证序号。界面只加载了 100 条，长列表虚拟化和持续滚动帧率尚未验收。 |

### Web 体积

本机 Chrome 新上下文，按 Resource Timing 的 `transferSize` 汇总子资源，含请求开销。未裁剪且未压缩的首次试跑约 88.2 MB，裁剪后未压缩约 60.2 MB，最终 Brotli 版约 22.6 MB，121 项资源走 Brotli。各轮之间还有少量 UI 调整，只适合比较量级。最终一次从导航到首次历史接口响应约 1.75 秒，包含服务端登录，不代表公网加载或首次可操作时间。随包 [Noto Sans SC](https://github.com/google/fonts/tree/main/ofl/notosanssc) 压缩后约 8.49 MB，许可在 [OFL.txt](DuChat.Probe/Assets/Fonts/OFL.txt)。后续优先验证按字形范围拆包与弱网加载。

## 复现

环境为 Windows、PowerShell 7.4+、Python 3.10+、.NET 11 SDK、.NET 10 运行时、JDK 21、Android SDK 和 x86_64 模拟器。Uno.Sdk 7.0.22 固定在本目录的 global.json，实际 Uno.WinUI 为 7.0.65。请在此目录执行命令。已有验证进程时直接使用 5297，重新构建前关闭本原型的 Windows 窗口并停止测试服务。

```powershell
dotnet workload install android wasm-tools
./run.ps1
```

`run.ps1 -NoServer` 仅构建，`run.ps1 -SkipBuild` 直接启动已有产物。启动后打开 http://127.0.0.1:5297/ 。另开一个 PowerShell，在本目录启动其他客户端。

```powershell
./DuChat.Probe/bin/Release/net11.0-desktop/DuChat.Probe.exe
adb devices
# 按实际的 x86_64 模拟器序列号调整
$serial = 'emulator-5580'
adb -s $serial reverse tcp:5297 tcp:5297
adb -s $serial install -r ./DuChat.Probe/bin/Debug/net11.0-android/dev.duchat.unoprobe-Signed.apk
adb -s $serial shell monkey -p dev.duchat.unoprobe -c android.intent.category.LAUNCHER 1
```

[demo.py](demo.py) 只监听本机。5296 是临时启动的现有后端，5297 提供静态页面和测试账号自动登录代理。它会临时生成密码和邀请码，退出后丢弃本轮数据。此入口允许本机访问者使用同一个体验账号，仅限开发演示，不要对外部署。前台运行时按 Ctrl+C 停止。后台运行时可在仓库的 `data/uno-proof` 下创建 `stop-进程号` 空文件通知 Python 进程退出。

[verify.cjs](verify.cjs) 使用本机 Chrome 和 Playwright，可在准备好 Node 环境后运行 `node verify.cjs`。测试会向临时群发送一条中文消息。加 `--snapshot` 仅记录当前状态，不写消息。测试通过固定视口操作 Skia 绘制区域，若改动布局需要更新坐标。Windows 测试时可将 `DUCHAT_PROBE_SCREENSHOT` 环境变量设为本地 PNG 路径，客户端加载会话或滚至底部时会覆盖该文件。默认关闭。

## 迁移判断

共享布局、输入、图片与消息显示已可行。建议保留原客户端，下一步在这个原型里做消息列表虚拟化、SignalR 重连补齐、离线队列、推送和真机输入法验证。当前只轮询所选房间的新增消息，间隔约 1.5 秒。搜索只筛选会话标题。海报使用内置 SVG 与演示消息配对，不包含上传下载。多用户登录、已读、编辑、删除和权限管理不在此次原型范围内。
