# 随口问

悬浮在桌面上的一个小圆球。想问一句简单的事，比如某个词英文怎么说、这句话怎么回、某本书哪里能买，点一下圆球或者按快捷键，问完就关，不留记录。

做它的原因很简单：电脑上装了很多 AI，但每个都在干正事，查一个小问题反而没有地方问。

## 它能做什么

- 圆球可以拖到屏幕上任何位置。点一下，或按快捷键呼出小窗（Mac：Option + A；Windows：Alt + Q）。
- 输入问题，回车，回答直接显示在小窗里。
- 小窗开着的时候可以接着追问，最多带上最近 6 轮。按 Esc 关掉，这几轮就全部清空。
- 需要最新信息、价格或链接时，它会自己联网搜索，并在回答下面列出来源。
- 不保存任何对话记录。

## 下载

- **Mac**（macOS 13 及以上，Intel 和 Apple 芯片通用）：[SuiKouWen-mac-1.0.0.zip](https://github.com/vickysy/suikouwen/releases/latest/download/SuiKouWen-mac-1.0.0.zip)
- **Windows**（Windows 10 / 11）：[SuiKouWen-windows-1.0.0.zip](https://github.com/vickysy/suikouwen/releases/latest/download/SuiKouWen-windows-1.0.0.zip)

## 第一次打开会被系统拦一下

这是个人做的小工具，没有花钱做苹果的公证，也没有买 Windows 的代码签名，所以第一次打开时系统会提醒。照下面做一次就行。

**Mac**

1. 解压，把「随口问」拖进「应用程序」文件夹，双击打开。
2. 系统提示无法打开时，点「完成」。
3. 打开「系统设置 → 隐私与安全性」，往下翻，找到关于「随口问」的那一行，点「仍要打开」。

**Windows**

1. 解压，双击 `SuiKouWen.exe`。
2. 看到「Windows 已保护你的电脑」时，点「更多信息」，再点「仍要运行」。

## 需要自己准备一个 DeepSeek API Key

随口问背后调用的是 DeepSeek 的模型，Key 要你自己申请：

1. 打开 [platform.deepseek.com](https://platform.deepseek.com/api_keys)，注册并登录。
2. 在「API Keys」里创建一个 Key。DeepSeek 按用量收费，需要先给账户充值。
3. 第一次提问时，随口问会弹出一个框，把 Key 粘贴进去保存。

Key 只存在你自己的电脑上（Mac 是一个只有你的账户能读的文件，Windows 用系统自带的加密），只会发给 DeepSeek。

## 你的问题发到了哪里

问题从你的电脑直接发给 DeepSeek 的接口，不经过别的服务器。这个工具没有后台，也没有任何统计，我看不到谁在用、问了什么。

## 已知的不足

- Mac 版在 macOS 26 上是玻璃效果；更早的系统会退回普通的毛玻璃，这部分没有在实机上测过。
- Windows 版是普通的浅色 / 深色小窗，不是毛玻璃。它只在 GitHub 提供的 Windows 测试机上跑过自动测试，没有在更多真实电脑上试过。
- 快捷键暂时不能自己改。如果和别的软件冲突，就用鼠标点圆球。
- 回答是 AI 生成的，可能出错。重要的事请自己再核对一遍。

遇到问题可以在这个仓库的 Issues 里告诉我。

## 自己编译

- Mac：需要 Xcode 命令行工具，运行 `mac/build.sh`，生成的 App 在 `mac/build/` 里。
- Windows：需要 .NET SDK，运行 `dotnet build windows/SuiKouWen.csproj -c Release`。
