# Touchpad Smoother（触摸板光标平滑）

让 Windows 精密触摸板在高刷新率屏幕上的光标移动更顺滑。

很多笔记本内置触摸板每秒只上报约 125 次位置（约每 8 ms 一次）。在 120–240 Hz 的屏幕上，有些帧拿不到新的光标位置，光标看起来就会一跳一跳、发飘，哪怕触摸板本身工作正常。Touchpad Smoother 会接管这些由触摸板产生的移动，在两次上报之间把光标“铺”过去，让每一帧都有新的位移。

**English:** [README.md](README.md)

- **只平滑触摸板。** 鼠标移动会直接交给 Windows，不会被平滑，也不会被加延迟（90 ms 重叠的例外见[已知限制](#已知限制)）。
- **最平滑**：约增加 10 ms 延迟，运动最均匀。**低延迟**：约增加 5 ms，会稍微预测前方，急停时可能过冲几像素。
- **同步屏幕刷新**（默认开启）：按屏幕每次刷新来放置光标，额外增加约 1.5 ms。
- 不需要驱动、不需要管理员权限、不联网。从托盘退出后，系统就恢复原样。

在联想拯救者笔记本的内置精密触摸板（ELAN）和 240 Hz 屏幕上实测。

## 前提条件

- Windows 10 或 11。Windows 自带的 .NET Framework 4.x、PowerShell 5.1 和 C# 编译器可直接使用，无需额外安装。
- 必须是 **Windows 精密触摸板（Precision Touchpad）**。程序监听的是 HID 数字化仪触摸板报告（Usage Page `0x0D`，Usage `0x05`）。使用厂商私有驱动的老触摸板可能不提供这种报告，因此无法被平滑。
- **要平滑生效：必须关闭“增强指针精确度”，并把指针速度调到中间档**（设置 → 蓝牙和其他设备 → 鼠标）。其他设置下，Windows 会按“小数像素”移动光标，程序会自动让路，而不是强行接管。触摸板自己的速度和加速设置是独立的，不会被改动。
- 只在和主显示器缩放比例相同的屏幕上平滑；缩放不同的屏幕交给 Windows 原生处理。

## 下载

最新版本见 **[Releases 页面](https://github.com/sammillerpersonal-dot/touchpad-smoother/releases/latest)**。有两种用法。

**方式 A：`TouchpadSmoother.exe`（最简单）**

- 下载后双击，托盘会出现图标。
- exe 没有代码签名，Windows SmartScreen 会提示。点“更多信息” → “仍要运行”。
- 如果开启了 **Smart App Control**，Windows 可能直接拦截未签名的 exe，此时用方式 B。

**方式 B：脚本版（兼容 Smart App Control）**

1. 从 Release 下载 `touchpad-smoother-<版本>.zip`，或克隆本仓库，然后解压。
2. 解除文件锁定，否则 PowerShell 会拒绝运行脚本。在解压后的文件夹里打开 PowerShell：
   ```powershell
   Get-ChildItem -Recurse | Unblock-File
   ```
3. 双击 **`Start Touchpad Smoother.cmd`**，约一秒后托盘出现图标。

   这个启动器每次启动都会在内存里编译 C# 源码，所以没有 exe 会被拦截。

想自己构建 exe，运行 `build.cmd`，产物在 `out\TouchpadSmoother.exe`。

## 使用

- 托盘图标表示状态：绿色=开启，灰色=关闭，橙色=因前台有全屏应用而暂停。鼠标悬停可以看到状态和估算的触摸板上报率（仅供显示）。
- 右键托盘图标：最平滑 / 低延迟、同步屏幕刷新、开机自启、退出。双击图标或按 **Ctrl+Alt+Shift+M** 可以临时开关平滑。如果热键被别的程序占用，菜单和启动提示会说明。
- **全屏时暂停** 默认开启，避免影响游戏。如果普通窗口（例如开启任务栏自动隐藏时的最大化窗口）让图标变橙色，取消勾选即可。
- **开机自启** 会写入一个指向当前文件夹的启动项；如果以后移动了文件夹，关掉再打开一次。
- 设置保存在 `HKCU\Software\TouchpadSmoother`。
- 如果 Windows 拒绝了触摸板的 Raw Input 注册，会弹出托盘提示，并在 `%LOCALAPPDATA%\TouchpadSmoother\diag.log` 写一条简短诊断。

## 工作原理

- 低级鼠标钩子（`WH_MOUSE_LL`）会截获光标移动。一个隐藏的 Raw Input 窗口监听精密触摸板的 HID 报告（数字化仪页 `0x0D`，触摸板用途 `0x05`）。只有在最近 90 ms 内收到过触摸板报告时，这次移动才会被接管；否则原样交给 Windows。
- 被接管的移动会累加到目标位置。渲染线程按照最近几次上报的轨迹，把光标放在“落后一个上报间隔”的位置（低延迟模式落后半个间隔），再通过 Windows 自己的输入队列（`SendInput` 绝对坐标）发出去，因此顺序不会乱。
- **同步屏幕刷新**（默认开启）：等待光标所在屏幕的下一次刷新（`D3DKMTWaitForVerticalBlankEvent`），在刷新前约 2 ms 放好光标，让每一帧都按它显示时刻的位置移动。能自适应刷新率；拿不到刷新信号（远程桌面、部分驱动）时会自动退回 1000 Hz 定时器。代价是约 1.5 ms 额外延迟，可在菜单里取消比较。
- 上报间隔是动态测量的，所以能自动适应触摸板。触摸板自身的加速由 Windows 先处理，程序在它输出的光标位置上再做平滑。
- 它不提高硬件上报率，只是在两次报告之间做插值。

## 测试

`src/Tests.cs` 里有两个测试：

- **离线测试**：用模拟的 90、125、250 Hz 触摸板报告检查平滑算法，并检查 90 ms 触摸板判定窗口。
- **`--live`**：在主屏上驱动真实光标，用模拟触摸板移动检查平滑效果，并检查鼠标移动是否原样放行。测试期间手不要碰鼠标，也不要运行另一个 Touchpad Smoother 实例；真实鼠标一动，本轮测试就会被标成 INVALID。这个测试对显示缩放敏感，属于开发者诊断工具，不适合当作稳定的自动化回归测试。

```powershell
powershell -NoProfile -STA -ExecutionPolicy RemoteSigned -File .\run-tests.ps1
powershell -NoProfile -STA -ExecutionPolicy RemoteSigned -File .\run-tests.ps1 -Mode --live
```

最近一次离线测试：**PASS**。模拟 125 Hz 触摸板输入，按 185 fps 采样：

| 125 Hz 输入 | 无位移的帧 | 步长不均匀度（CV） |
|---|---:|---:|
| 不处理 | 159 帧中有 52 帧 | 0.70 |
| 最平滑 | 159 帧中有 0 帧 | 0.16 |
| 低延迟 | 159 帧中有 0 帧 | 0.20 |

90 Hz、250 Hz 的用例也通过，触摸板判定窗口测试也通过。

## 已知限制

- **这是软件平滑，不是提高回报率。** 会增加约 5–10 ms 延迟（开启刷新同步再加约 1.5 ms）。低延迟模式在急停时可能过冲几像素；手指停下后，缓冲区里的位移还会在几毫秒内走完。
- **只支持精密触摸板。** 不暴露标准 HID 触摸板报告的设备无法识别，也不会被平滑。
- **90 ms 重叠：** 如果鼠标移动发生在最后一次触摸板报告后约 90 ms 内，可能被当成触摸板移动而平滑；反过来不会。快速在触摸板和鼠标之间切换时，会有很短的过渡窗口。
- **要求整像素指针设置。** 开启指针加速、指针速度不在中间档，或屏幕缩放和主屏不同时，程序会让路。见[前提条件](#前提条件)。
- 只改变光标移动。点击、双指滚动和精密触摸板手势仍由 Windows 正常处理。
- 以管理员身份运行的窗口：如果 Windows 阻止了平滑移动，程序会退回到直接放置光标，这条路径测试不多。
- 关闭刷新同步时，光标总位移可能比触摸板实际移动多约 1–2%。同步模式发出的移动少得多，很少出现。
- 读取原始鼠标输入的游戏不受平滑影响；使用 Windows 光标的游戏会受影响，所以默认全屏时暂停。

## 文件

- `src/Core.cs`：平滑算法、触摸板判定和钩子引擎。
- `src/App.cs`：托盘程序和触摸板 Raw Input 监听。
- `src/Tests.cs`：测试。
- `TouchpadSmoother.ps1` 和 `Start Touchpad Smoother.cmd`：启动器。
- `build.cmd`：构建可选的 exe。
- `run-tests.ps1`：运行测试。

## 致谢与许可

Touchpad Smoother 基于 [Cursor Smoother](https://github.com/7amoody1985/cursor-smoother)（作者 7amoody1985），遵循 MIT 许可证。底层钩子插值引擎、屏幕刷新同步和原始测试框架来自该项目。

本项目新增了精密触摸板识别与判定，移除了“所有设备”模式，并加入了以触摸板为中心的界面、测试、文档和打包。

另外感谢 [Touchpad Booster](https://github.com/SunGoat1001/touchpad-booster)（作者 SunGoat1001）公开演示了通过 Raw Input 区分精密触摸板输入和鼠标输入的思路。Touchpad Smoother 的触摸板监听器是为本项目单独实现的，没有包含 Touchpad Booster 的代码。

MIT，详见 [LICENSE](LICENSE)。
