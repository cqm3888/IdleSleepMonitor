# IdleSleepMonitor (Power Management)

基于 WPF (.NET 10) 的 Windows 智能空闲监测与电源/网络配置工具。

## 功能特性
- **空闲检测 (`IdleDetector`)**：监测系统用户无操作空闲时间。
- **自动睡眠与倒计时 (`CountdownWindow`, `PowerManager`)**：达到预设空闲时间后弹出倒计时提醒并平滑触发系统睡眠。
- **网络监控与适配器控制 (`NetworkHelper`, `NetworkConfigurator`)**：监测网络连接状态、适配器状态及流量。
- **电源请求管理 (`PowerRequests`)**：检查与管理系统阻止休眠的电源请求。

## 技术栈与运行环境
- **UI 框架**：WPF (Windows Presentation Foundation)
- **目标框架**：.NET 10.0 (`net10.0-windows`)
- **系统要求**：Windows 10 / Windows 11

## 快速开始
1. 使用 Visual Studio 2022 / VS Code 打开项目。
2. 运行/编译 `IdleSleepMonitor/IdleSleepMonitor.csproj`。
