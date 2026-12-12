# 种子开局 / Seeded Start

在 **标准、极速（Blitz）、恐惧（Dread）** 的单机或多人新局选人界面指定种子。留空或只输入空白时使用游戏原生随机种子。

- **仅房主需要安装**。客机可不安装；最终种子由原生开局消息传给全队。
- 复用游戏自定义房的种子标签、字体、本地化和输入控件。
- 客机不显示新增输入框，避免把加入房间时的旧值当成房主正在编辑的种子。
- 原版自定义房继续使用自己的种子框和实时同步逻辑；每日挑战、读档房不在修改范围内。

作者：`@Bilibili我叫煎包`。技术 ID、目录和程序集仍为 `StandardSeedHost`，显示名称更改不影响现有条目归属。

## 当前状态

当前源码与本地包体为 **v0.3.0**，独立仓库为 [Jianbao233/STS2-StandardSeedHost](https://github.com/Jianbao233/STS2-StandardSeedHost)。

当前游戏验证对象：**public-beta v0.113.1 / Steam build 26660232 / commit d09d48e5**。
本次安装的 `sts2.dll` SHA256：`62ECBE91093E1FA862DE4329AAC865209DCB297804CAF0F0520D92D8C0B4A9C3`。

工坊条目 **3813586987** 已于 **2026-11-22** 成功更新至 **v0.3.0**，保持 **private（私有）**。
本次包含新名称、封面、包体和英/简中文案；Steam 原生 API 回读两种语言的完整标题、说明均与提交内容一致。
内容清单为 `8573083267159549684`，包体 58,989 B，封面 322,151 B。历史 v0.2.0 于 2026-10-05 私有上传。

## 为什么仍需要这个功能

v0.113.1 的普通标准、Blitz、Dread 选人界面都没有种子输入框，默认随机开局。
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
    └── g0.113.1/StandardSeedHost.Impl.dll
```

启动器按实际游戏版本精确匹配，否则选择不高于它的最高实现。`min_game_version` 保持最低支持版本 `0.107.1`。
版本分发目录用于选择实现；它本身不代表每个后续游戏版本都已经通过实机验收。

编译依赖 .NET 9、Godot.NET.Sdk 4.5.1 和游戏 DLL；不依赖 RitsuLib。

```powershell
# 只构建并更新 staging，不部署、不操作工坊
.\build.ps1 -NoLocalDeploy

# 构建并部署到本机游戏；游戏必须已退出
.\build.ps1

# 另外同步本地工坊 content，不上传
.\build.ps1 -StageWorkshop
```

旧版本实现使用 `tools/sts2_sdk_by_version/v0.107.1` 和 `v0.111.0+build24724944`。
安装游戏不低于 v0.113.0 时，脚本另外直接针对其实际 DLL 构建一个精确版本目录；本轮为 `g0.113.1`。
不要仅凭 `release_info.json` 判断同版本号重发后的二进制兼容性。

**当前 staging 真源为 `torelease/StandardSeedHost/`。** `torelease/` 根目录若有旧的扁平 v0.1.0 残留，不可用于部署或上传。
`release/` 用于本地历史 ZIP；staging、发行包和构建缓存都不进入 Git。

## 验证

托管层回归探针不启动游戏：实际加载目标游戏 DLL 和对应实现，检查权威种子写入、零显示广播、空白随机、启动冻结、客机权限、自定义房原生同步及种子规范化。

```powershell
dotnet run -c Release --project tests/ManagedProbe -- <游戏DLL目录> <实现DLL绝对路径> [缺失依赖补充目录]
```

游戏内验证使用独立的测试观察器，测试资料、设置、存档、临时文件和日志均隔离。它通过游戏原生 fastmp 创建真实 ENet 房间和握手，读取原生开局回调与实际 Run RNG。
房主单装场景下客机**不加载 StandardSeedHost 实现**，仅加载独立测试观察器；观察器不安装产品补丁。

```powershell
.\verify-in-game.ps1                  # 八个场景
.\verify-in-game.ps1 -Case StandardHostOnly
.\verify-in-game.ps1 -Case All -Capture # 三种单机模式另外保存真实渲染截图
```

场景覆盖：三种模式房主单装指定种子、标准模式随机开局、标准模式双方安装、三种模式单机开局。
脚本拒绝干扰已运行的游戏，只清理自己启动的进程与测试观察器。用户正常资料的启用状态不会被修改。
这是本机双进程 ENet 与开局验证，不等于远程 Steam 联机或完整对局验收。

2026-11-22 的具体结果见 `VALIDATION.md`。

## 名称与封面

显示名称：**种子开局 / Seeded Start**。
新封面主图为 `art/cover-seeded-start.png`，工坊尺寸版本为 `art/image.png`（1024×1024，约 315 KiB）。
使用内置 imagegen 制作，提示词保存在 `art/cover-prompt.txt`。旧封面母版留作历史参考。

## v0.3.0 变更

- 修复房主单装时，编辑种子导致裸客机收到不支持的显示消息并报错。
- 为 Blitz、Dread 普通新局提供种子输入；旧游戏不存在这些界面时自动跳过。
- 空白输入按随机处理，开局期间冻结种子，避免输入光标被程序回写重置。
- 使用底部锚点和直接 offsets 定位，随屏幕布局变化保持在左下角。
- 添加当前安装版本的精确实现、托管回归与隔离游戏测试。
- 更名、更新封面，并纠正文档中的上传状态、加入同步与兼容性保证。
