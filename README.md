# 种子开局 / Seeded Start

在 **标准、极速（Blitz）、恐惧（Dread）** 的单机或多人新局选人界面指定种子。留空或只输入空白时使用游戏原生随机种子。

- **仅房主需要安装**。客机可不安装；最终种子由原生开局消息传给全队。
- 复用游戏自定义房的种子标签、字体、本地化和输入控件。
- 客机不显示新增输入框，避免把加入房间时的旧值当成房主正在编辑的种子。
- 原版自定义房继续使用自己的种子框和实时同步逻辑；每日挑战、读档房不在修改范围内。

作者：`@Bilibili我叫煎包`。技术 ID、目录和程序集仍为 `StandardSeedHost`，显示名称更改不影响现有条目归属。

## 当前状态

当前源码与本地包体为 **v0.3.1**，独立仓库为 [Jianbao233/STS2-StandardSeedHost](https://github.com/Jianbao233/STS2-StandardSeedHost)。

本轮验证使用 **v0.115.0 / Steam build 27301894 / commit 5b7e59a8**。游戏 DLL 的校验值和验证范围见 [VALIDATION.md](VALIDATION.md)。

[工坊条目](https://steamcommunity.com/sharedfiles/filedetails/?id=3813586987) 的历史上传记录见验证文档。本文记录本地构建版本，当前订阅下发版本以工坊内容为准。

## 为什么仍需要这个功能

v0.115.0 的普通标准、Blitz、Dread 选人界面都没有种子输入框，默认随机开局。
这三种模式的 `StartRunLobby` 都保留了种子字段，开局使用同一套原生生成和下发流程，因此可以加入种子入口。

Blitz 和 Dread 是独立游戏模式，不是固定每日种子挑战。原版自定义房在对应模式解锁后也能选择它们并设置种子；本 mod 的作用是为这些模式的普通新局提供直接输入入口。
种子不会消除游戏版本、模式、玩家队伍和其他模组差异对局面产生的影响。

## 房主单装的同步机制

v0.2.0 直接调用原生 `StartRunLobby.SetSeed()`。该方法会广播 `LobbySeedChangedMessage`，裸客机的普通模式界面收到后会执行尚未实现的 `SeedChanged()` 并报错。

v0.3.0 在支持的普通新局中拦截 `SetSeed()`：

1. 仅房主或单机可以编辑，更新房主本地的权威种子字段。
2. 编辑阶段不广播种子显示消息，也不需要客机安装补丁。
3. 所有人准备后，原版仍执行 `SeedHelper.CanonicalizeSeed`；空输入使用原生随机生成。
4. 原生 `LobbyBeginRunMessage` 下发最终种子，客机使用它创建实际的 Run RNG。
5. 开局已经开始时忽略后续编辑，避免启动阶段改变种子。

原版自定义房的实时种子同步不经过此分支。旧房主发来的显示更新在已安装新版的客机上也会被安全接收。
不再宣称“未改协议就绝对没有同步风险”；验证范围见下文。

## 包体与构建

```text
StandardSeedHost/
├── mod_manifest.json
├── StandardSeedHost.dll                 # 版本加载器
└── bin/
    ├── g0.107.1/StandardSeedHost.Impl.dll
    ├── g0.111.0/StandardSeedHost.Impl.dll
    ├── g0.113.0/StandardSeedHost.Impl.dll
    ├── g0.113.1/StandardSeedHost.Impl.dll
    ├── g0.114.0/StandardSeedHost.Impl.dll
    └── g0.115.0/StandardSeedHost.Impl.dll
```

启动器按实际游戏版本精确匹配，否则选择不高于它的最高实现。`min_game_version` 保持最低支持版本 `0.107.1`。
版本分发目录用于选择实现；它本身不代表每个后续游戏版本都已经通过实机验收。

编译依赖 .NET 9、Godot.NET.Sdk 4.5.1、共享 ModVersionLoader 工程及游戏 DLL，不依赖 RitsuLib。验证脚本使用 PowerShell 7.4 或更新版本。

```powershell
# 只构建并更新 staging。若 v0.113.1 的 SDK 另存，可通过 -Sdk1131Dir 指定其游戏 DLL 所在目录。
.\build.ps1 -NoLocalDeploy

# 构建并部署到本机游戏；游戏必须已退出
.\build.ps1

# 另外同步本地工坊 content，不上传
.\build.ps1 -StageWorkshop
```

构建使用 `-SdkRoot` 下的 `v0.107.1`、`v0.111.0+build24724944`、`v0.113.0+build26625880`、`v0.114.0+build26909018` 和 `v0.115.0+build27301894`。
本机安装 v0.115.0 时直接校验和引用该安装目录中的游戏 DLL。每个实现独立重编译，避免增量构建复用另一目标的 DLL。
本轮发行包另含 v0.113.1 build 26660232 的精确实现。复现六目录包时，将该版本 SDK 放入 `v0.113.1+build26660232` 或传入 `-Sdk1131Dir`。没有这份快照时，构建输出五个目录，v0.113.1 可回退至 `g0.113.0`。

**当前 staging 真源为 `torelease/StandardSeedHost/`。** `torelease/` 根目录若有旧的扁平 v0.1.0 残留，不可用于部署或上传。
`release/` 用于本地历史 ZIP；staging、发行包和构建缓存都不进入 Git。

## 验证

托管层回归探针不启动游戏：实际加载目标游戏 DLL 和对应实现，检查权威种子写入、零显示广播、空白随机、启动冻结、客机权限、自定义房原生同步及种子规范化。

```powershell
dotnet run -c Release --project tests/ManagedProbe -- <游戏DLL目录> <实现DLL绝对路径> [缺失依赖补充目录]
```

游戏内验证使用独立的测试观察器。脚本从 `-GameDir` 复制游戏文件到 `-OutDir` 下的新目录，隔离资料、设置、存档、临时文件和日志，运行结束清理游戏副本并保留证据。测试使用游戏原生 fastmp 与 ENet 握手，观察器将固定的测试端口改为 `-Port`，读取原生开局回调与实际 Run RNG。
房主单装场景下客机**不加载 StandardSeedHost 实现**，仅加载独立测试观察器；观察器不安装产品补丁。

```powershell
.\verify-in-game.ps1 -Port 34750      # 八个开局场景和两种解锁状态
.\verify-in-game.ps1 -Case StandardHostOnly
.\verify-in-game.ps1 -Case All -Capture # 三种单机模式另外保存真实渲染截图
```

场景覆盖：三种模式房主单装指定种子、标准模式随机开局、标准模式双方安装、三种模式单机开局。
额外检查原生单机和房主菜单在未解锁、已解锁进度下的按钮状态。脚本只清理自己启动的进程和测试副本，不改动游戏安装目录和日常资料。
这是本机双进程 ENet 与开局验证，不等于远程 Steam 联机或完整对局验收。

历次结果见 [VALIDATION.md](VALIDATION.md)。

## 名称与封面

显示名称：**种子开局 / Seeded Start**。
新封面主图为 `art/cover-seeded-start.png`，工坊尺寸版本为 `art/image.png`（1024×1024，约 315 KiB）。
使用内置 imagegen 制作，提示词保存在 `art/cover-prompt.txt`。旧封面母版留作历史参考。

## v0.3.1 变更

- 为 v0.115.0 增加独立实现，保留旧版本目录，补齐 v0.113.0 和 v0.114.0。
- 沿用房主编辑、开局同步和原生解锁逻辑。新增未解锁、已解锁对照，检查启动器是否选择当前实现。

## v0.3.0 变更

- 修复房主单装时，编辑种子导致裸客机收到不支持的显示消息并报错。
- 为 Blitz、Dread 普通新局提供种子输入；旧游戏不存在这些界面时自动跳过。
- 空白输入按随机处理，开局期间冻结种子，避免输入光标被程序回写重置。
- 使用底部锚点和直接 offsets 定位，随屏幕布局变化保持在左下角。
- 添加当前安装版本的精确实现、托管回归与隔离游戏测试。
- 更名、更新封面，并纠正文档中的上传状态、加入同步与兼容性保证。
