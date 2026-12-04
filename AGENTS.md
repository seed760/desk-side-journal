桌宠项目的提交和测试约定见 [工作日志开头](deskpet/WORKLOG.md)。从仓库根目录运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\deskpet\build.ps1 -Test` 构建应用并执行主线回归。改动「看山快跑」或它的启动入口时，加上 `-IncludeKanshanRun` 一起运行小游戏专项。
