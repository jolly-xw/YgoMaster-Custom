# YgoMaster Custom

本仓库用于发布 YgoMaster 的自定义版本压缩包 `YgoMaster.zip`，可在本地离线游玩《Yu-Gi-Oh! Master Duel》的自定义内容。项目基于 [pixeltris/YgoMaster](https://github.com/pixeltris/YgoMaster)，离线进度不会与官方在线版互通。

> 本仓库仅发布打包文件，不包含源码。

## 安装与更新

1. 确保电脑上已有可用的 YgoMaster 目录。
2. 完全退出正在运行的 YgoMaster。
3. 备份自己的 YgoMaster 目录。压缩包中包含完整的 `Data/`，直接覆盖可能替换本地玩家进度、卡组、回放和设置。
4. 将 `YgoMaster.zip` 中的全部内容解压到已有的 YgoMaster 根目录，遇到同名文件时选择替换。
5. 双击运行 `Build.bat`。该脚本会结束残留的 YgoMaster 进程并启动 `YgoMasterClient.exe`。

请勿只替换 `YgoMaster.exe` 和 `YgoMasterClient.exe`。运行还需要压缩包中的 `YgoMasterLoader.dll`、`Build.bat` 以及 `Data/` 目录。

## 发布内容

| 文件或目录 | 说明 |
| --- | --- |
| `YgoMaster.zip` | 可直接解压到 YgoMaster 根目录的发布包 |
| `Build.bat` | 清理旧进程并启动客户端的脚本 |
| `YgoMaster.exe` | YgoMaster 服务端程序 |
| `YgoMasterClient.exe` | 客户端程序 |
| `YgoMasterLoader.dll` | 客户端启动时需要的加载器组件 |
| `Data/` | 游戏配置、卡牌与模式数据，以及本地玩家数据 |
