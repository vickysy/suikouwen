# 随口问：给 AI 协作者的说明

木妈不写代码。这份说明是给接手这个项目的 AI 看的，新会话先读完再动手。

## 这是什么

悬浮在桌面上的问答小窗：点圆球或按快捷键，问一句，答完就关，不留记录。背后调用 DeepSeek，用户自备 API Key。有 Mac 和 Windows 两个版本，功能保持一致。

## 木妈定过的事

- 发布渠道是这个 GitHub 仓库的 Releases，不放官网（2026-12-11）。
- Mac 版不做苹果公证，Windows 版不买代码签名。第一次打开被系统拦的处理办法写在 README 里（2026-12-11）。
- 小窗开着时可以追问，最多带最近 6 轮；关掉小窗就全部清空。不做任何对话存储。
- 内存占用要小：Mac 只用 AppKit，Windows 用 WinForms，不要换成 Electron 这类框架。
- Mac 版要毛玻璃外观（macOS 26 用系统的玻璃效果）。

## 文件在哪

- `mac/main.swift`：Mac 版全部代码。`mac/build.sh` 编译本机自用版，`mac/build-release.sh` 编译通用版并用木妈电脑上的 Developer ID 证书签名、打成 zip。
- `windows/Program.cs`：Windows 版全部代码。`windows/test/mock.py` 是测试用的假 DeepSeek 服务器。
- `.github/workflows/windows.yml`：推送后在 GitHub 的 Windows 机器上编译并自动测试，截图和安装文件在这次运行的 Artifacts 里。
- 本机没有固定的项目文件夹，代码以这个仓库为准，要改就先 clone。

## 现在做到哪了

- 1.0.0 已发布（2026-12-11），Mac 和 Windows 安装包都在 Releases 里。
- 木妈自己的 Mac 上装的是同一个 1.0.0，在「应用程序」里，已打开开机自动启动。

## 发新版的步骤

1. 改版本号：`mac/main.swift` 的 `appVersion`、`mac/Info.plist`、`mac/build-release.sh` 里的文件名、`windows/Program.cs` 的 `Config.Version`、`windows/SuiKouWen.csproj`、README 里的下载链接。
2. Mac：在木妈的电脑上运行 `mac/build-release.sh`，得到 `mac/dist/SuiKouWen-mac-版本号.zip`。改完还要替换「应用程序」里那一份并重启它。
3. Windows：推送后等 Actions 跑完，下载 `SuiKouWen-windows` 这个 Artifact，把 exe 打成 `SuiKouWen-windows-版本号.zip`。
4. `gh release create` 上传两个 zip。

## 还没做、没测的

- Windows 版只在 GitHub 的 Windows Server 2025 测试机上跑过自动测试（第一次打开的说明、提问、追问、连真实接口）。真实的鼠标点击、拖动、Alt + Q、填 Key 的对话框、开机自动启动、深色模式、高分屏都没有人试过。
- Mac 版只在 macOS 26（Apple 芯片）上试过。macOS 13—15 走的是普通毛玻璃的备用画法，Intel 机器也没试过。
- 快捷键不能自己改。
- README 里还没有截图。

## 注意

- 测试用的开关（`SKW_API_URL`、`SKW_KEY`、`--ask` 这些）只在 DEBUG 编译里有，正式版里不能出现。发版前用 `strings` 查一遍。
- 不要读取或打印用户保存的 API Key。需要用真实接口测试时，让 App 自己去读，并事先告诉木妈会花一点她账户里的钱。
- 测试版会占用和正式版一样的快捷键，也会在木妈屏幕上弹窗。测试尽量在后台跑，测完马上关掉。
- DeepSeek 的接口文档在 https://api-docs.deepseek.com 。模型名（现在是 `deepseek-flash`）和联网搜索的写法可能会变，改之前先看文档，不要凭记忆写。
- README 是给下载的人看的，按木妈的写作规范写：是什么写什么，不夸大，有不足照实写。定稿归她。
