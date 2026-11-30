# WAOTP

简体中文 · [English](README.en.md)

WAOTP 把 Windows 通知中的验证码显示在屏幕右上角，点一下就能复制，输入框会保留焦点。没有主窗口，所有操作都在托盘图标的右键菜单里。

![WAOTP 小条：008214、点击复制，以及右上角的关闭符号](preview.png)

## 安装与首次使用

1. 在 [最新 Release](https://github.com/jtHeller/WAOTP/releases/latest) 下载名称以 **Setup.exe** 结尾的安装包。安装器可选简体中文或 English，只为当前用户安装，无需管理员权限。也可以下载 **portable.zip**，完整解压后运行 **WAOTP.exe**。
2. 在任务栏通知区域找到对勾气泡（可能在 **∧** 里）。右键选择 **试用小条** 可以先看效果，不需要授权。
3. 选择 **开启监听**。若 Windows 询问，允许读取通知；此后只处理新到达的通知。程序会记住监听开关。想停用时，在同一菜单选择 **暂停监听** 或 **退出**。

界面默认跟随 Windows 显示语言；在右键菜单 **语言 / Language** 可随时切换简体中文和英语。更改后连已经显示的小条也会切换。安装版可从开始菜单打开，在 Windows 的「应用和功能」或「已安装的应用」中卸载。

## 自动更新

从 **1.4.0** 起，WAOTP 运行后约 60–90 秒首次检查官方稳定版，之后每 15 分钟检查一次。更新会在后台下载并验证，等验证码横幅全部关闭、托盘菜单收起、通知权限请求结束后，才原地升级并重启托盘。安装前若又来了一条验证码，升级会继续等。语言和监听设置都会保留。不安装系统服务，也不重启 Windows。

右键托盘图标 → **更新** 可查看当前版本、立即检查或关闭 **空闲时自动更新**。关闭后没有后台更新请求；手动检查只提示发现的新版本，可再点 **下载并在空闲时安装**。安装版保留安装记录，普通便携版只更新自己的文件。以管理员身份运行、由 Windows 程序包管理或放在不支持的位置时，可从发布页手动更新。

**1.3.x 升级须先运行一次[新安装包](https://github.com/jtheller/WAOTP/releases/latest)，或替换一次便携版。** 旧版没有更新器。之后无需重复手工安装。

## 小条与托盘

小条采用 Windows 8 风格的纯色直角外观，没有边色条。整块横幅沿鼠标所在屏幕的右边缘水平滑入，先快后缓，贴边停住；文字、底色和 **×** 一起移动。进退场参考微软 [WinJS 的边缘动画](https://github.com/winjs/winjs/blob/master/src/js/WinJS/Animations.js)，由 Windows 桌面合成器播放。

第一行是验证码，第二行是「点击复制」。点击正文或空白处会复制，短暂显示「已复制」后滑出。点 **×** 或等满 **15 秒** 也会向右滑出，但不会复制。每屏最多同时显示三条。关闭 Windows 动画效果时，小条直接出现和消失。

横幅背景跟随 Windows **设置 → 个性化 → 颜色** 中的强调色，验证码、「点击复制」和 **×** 自动选用对比度更高的黑色或白色。更换强调色时，屏幕上的小条也会立即换色。开启 Windows 高对比度或对比度主题时，改用该主题的选中项背景和文字色。

托盘图标没有背景。浅色任务栏使用黑色线条，深色任务栏使用白色线条；Windows 和应用分别设置颜色时，以 Windows 模式为准。

![同一托盘图标在浅色和深色任务栏上的效果](tray-preview.png)

## 识别范围和隐私

| 通知标题或正文 | 点击复制的内容 |
| --- | --- |
| 订单 765432，验证码 004812，五分钟内有效。 | `004812` |
| 标题「驗證碼」，正文「００３９」 | `0039` |
| Your sign-in code is 120 034. | `120034` |
| Your security code is AB12-CD34. | `AB12-CD34` |
| 邮件标题「porkbun.com \| Email Code」，正文先写说明，下一行是 VXQKJZMPTR | `VXQKJZMPTR` |
| 标题「验证你的身份」，正文「请在原页面输入 054183 以继续」 | `054183` |
| 只有一行 A7b9C2 | `A7b9C2` |
| 本次口令：「青山见」 | `青山见` |
| Error code: 004812 / 订单号：123456 | 不弹条 |

WAOTP 会把同一条通知的标题和正文预览一起判断。像「Email Code」「两步验证」「Confirm your sign-in」这样的提示可以和码隔开好几行，不依赖发件人名单。除数字和有明确标记的短语外，也支持最长 16 个字母或字母数字组合，以及带分组的码；前导零和大小写都会保留。

没有验证提示时，独占一行、看起来像随机串的长大写字母也能识别。链接、邮箱和标成订单号或工单号的值不会作为候选；若两个不同的值同样可信，则不弹条。Windows 预览只显示链接或把码截断时，仍需打开原消息。

WAOTP 使用 Windows 的 [通知监听 API](https://learn.microsoft.com/en-us/windows/apps/develop/notifications/app-notifications/notification-listener)。通知和验证码只在本机处理，不记录，也不会随更新请求上传。更新器只匿名读取本项目的 GitHub Releases 及其官方下载节点，不读取剪贴板。只有点击小条才写剪贴板，并设置 [Windows 剪贴板历史和云同步排除标记](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-formats)。监听前的旧通知不会补弹。只在应用内部显示、正文被隐藏、只含图片，或在两次读取间已撤回的通知，可能无法识别。

目标系统是 Windows 10 1607 及以上、Windows 11；已在 Windows 10 22H2 验证真实通知。若试用小条正常但收不到验证码，先确认原消息进入了 Windows 通知中心并含有可读文字，再从托盘菜单打开 **系统通知访问设置** 检查权限。某些桌面配置只提供通知列表、不提供变化事件，此时约每秒检查一次。

## 从源码构建

在 Windows PowerShell 5.1 运行下列命令。应用使用 Windows 自带的 .NET Framework 编译器及 WinRT 元数据；只有打安装包需要另装 [Unicode NSIS 3](https://nsis.sourceforge.io/Download)（已测试 3.12）。

```powershell
.\build.ps1 -Test
.\package.ps1
```

应用生成在 `app/WAOTP.exe`，安装器、便携 ZIP 和 SHA-256 校验文件生成在 `dist/`。若 NSIS 不在标准位置，用 `-MakeNsis` 指定编译器。打包时会重新编译并执行识别和去重测试。

普通构建不需要发布私钥。官方 OTA 使用 WAOTP 自己的 RSA 签名密钥；签名校验、空闲升级测试、密钥备份和发布步骤见[维护者说明](docs/UPDATES.md)。

- 已有通知权限的交互式桌面：`.\package.ps1 -DesktopSmoke` 会发送一条本地静音测试通知，验证系统强调色、已显示横幅的换色、切换语言、复制反馈、手动关闭和实际的 15 秒超时。不会更改 Windows 配色或剪贴板。
- 在交互式桌面运行 `.\build.ps1 -MotionProbe`，可测量测试横幅实际显示的位移间隔，并验证文字随横幅移动、界面线程短暂停顿时动画继续，以及滑入时的点击行为。测试只采样自建测试窗口，不保存画面。
- 未安装 WAOTP 且没有实例运行的测试账号：`.\tests\SetupSmoke.ps1 -Installer .\dist\WAOTP-1.5.1-Setup.exe` 检查中英文安装、运行中升级及卸载，确认保留无关文件。
- 如需单独的 Windows 程序包身份，便携 ZIP 附有声明通知能力的 [包清单](app/AppxManifest.xml)。在开启开发人员模式的开发机上退出 WAOTP，然后在解压目录执行 `Add-AppxPackage -Register (Resolve-Path .\AppxManifest.xml).Path`，从开始菜单启动。保留解压目录；取消注册用 `Get-AppxPackage -Name JTWorks.CodeStrip | Remove-AppxPackage`。普通安装无需此步骤。
