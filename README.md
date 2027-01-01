# CodeHelper 验证码助手

Windows 11 x64 托盘应用。在自己的电脑上用「手机连接」配对 iPhone 后，CodeHelper 可从本机消息预览或手机连接通知识别短信验证码，并自动复制到剪贴板。也可以手动从已复制的短信提取验证码。

## 构建

在源码根目录运行以下命令。脚本使用 Windows 自带的 .NET Framework 编译器和 WinRT 元数据，运行逻辑测试并生成 `CodeHelper.exe`。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1 -Test
```

## 第一次使用

1. 在 Windows「手机连接」中配对 iPhone，允许同步信息和通知。
2. 运行 `CodeHelper.exe`，点击「试复制 012345」，在空白记事本粘贴以检查剪贴板。
3. 点击「开始自动复制」，按 Windows 提示允许通知访问。关闭窗口会收起到托盘，托盘菜单可以暂停或退出。
4. 使用虚构验证码的测试短信检查取码。若自动取码不可用，可以复制一条短信，再在助手中点击「从已复制的短信提取验证码」。

## 权限与隐私

- 应用在本机处理短信预览和通知。Windows 的通知权限覆盖所有应用，CodeHelper 仅读取手机连接来源的新通知正文。
- 剪贴板内容会被验证码替换。CodeHelper 会请求排除 Windows 剪贴板历史和云同步，正常运行时约 180 秒后尝试清除。第三方剪贴板工具仍可能保存内容。
- 系统提醒只显示复制状态。锁屏时暂停自动复制。手机连接更新可能改变消息预览格式。

## 许可证

本项目采用 [MIT 许可证](LICENSE)。
