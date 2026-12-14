# 任务栏组件

Lustre 使用 Charles Milette 和 TranslucentTB 贡献者提供的 **ExplorerTAP**，通过[任务栏外观接口](https://github.com/TranslucentTB/TranslucentTB/blob/2026.4/ExplorerTAP/ITaskbarAppearanceService.idl) 调整 Windows 11 原生任务栏。图库、主屏文件夹磨砂和系统任务栏模式可独立使用。

## 使用全透明或磨砂任务栏

1. 从 [TranslucentTB 2026.4 官方发布页](https://github.com/TranslucentTB/TranslucentTB/releases/tag/2026.4) 获取 x64 便携包。
2. 将原封不动的 `ExplorerTAP.dll` 放到本目录，使它位于 `Lustre.exe` 旁的 `Engine\ExplorerTAP.dll`。避免同时运行其他任务栏外观工具。
3. 在仓库根目录检查文件散列和 Windows 签名。

```powershell
$dll = '.\Engine\ExplorerTAP.dll'
$expected = 'EE4051D9E1805DC9B940CAA77816423F9CBA31A9F9B5EA51DB840405D365D19C'
if ((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash -ne $expected) {
    throw 'Unexpected ExplorerTAP.dll hash'
}
if ((Get-AuthenticodeSignature -LiteralPath $dll).Status -ne 'Valid') {
    throw 'Unable to verify the Windows signature'
}
```

4. 在「玻璃效果」中选择任务栏「全透明」或「磨砂」，点击「应用效果」。

`Lustre.Host.exe` 在连接组件前会匹配指定版本的 SHA-256。校验失败时可先将任务栏设为「系统」。更新组件时，应同时核验来源、接口、签名和散列。

[上游对应版本源码](https://github.com/TranslucentTB/TranslucentTB/tree/2026.4) · [TranslucentTB 许可文本](TranslucentTB-LICENSE.md) · [Lustre 任务栏客户端](../src/Taskbar.cs)
