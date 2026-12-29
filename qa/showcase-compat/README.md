# 展示柜、灯牌与新增商品分类回归

在游戏自带的 Mono 中运行独立测试，每组重新启动一个进程。需要 Windows x64、.NET 10 SDK、64 位 Python 3、游戏安装目录及各模组完整运行包。测试只读取程序集和模组数据。输出目录需为纯 ASCII 路径，默认位于本工作树的 stage 下。

## 运行方式

在仓库根目录用 PowerShell 7 执行，示例路径按本机安装位置替换。

    & ".\qa\showcase-compat\Test-Showcase.ps1" -GameRoot "<Game directory>" -ExpansionDll "<Test directory>\braindance_expansion\BraindanceExpansion.dll" -BillboardDll "<Test directory>\PawnshopBillboards\PawnshopBillboards.Mod.dll" -DonationDll "<Test directory>\probably_chest_cavity\ProbablyDonated.dll" -Python "<Python directory>\python.exe" -OutputDirectory "<Test directory>\showcase-results"

省略 `-DonationDll` 可只运行基础组。旧包对照可加 `-Baseline` 跳过仅适用于新版的灯牌缓存保护失效试验。测试失败时保留每组日志，禁止将这些文件、程序集和存档放入源码库或安装包。

## 基础组

- 超梦单独加载、超梦先加载、灯牌先加载、提前查询展示柜后再加载灯牌，以及只依赖灯牌公共接口。只安装各场景相关补丁。
- 正常移动使用原版 GameGridInventory.UncheckedAccept 和 Expel。同时直接替换测试集合，验证实体柜与灯牌缓存不一致时的恢复。BB 为灯牌查询结果数，shelf 为实体柜物品数。
- 核对过期商品、上架与撤回、灯牌开关、柜墙重复引用、同价排序、原版名额、其他模组增加分类和主动中止查询。基础组 UI 核对分类键。

## 《可能是捐的》联合组

- B 代表超梦，D 代表《可能是捐的》，A 代表灯牌。按日志标记的顺序装入原始程序集并执行 Harmony.PatchAll。两种双模组顺序各跑两次，三模组的六种排列各跑一次。十轮的固定随机输入从 0.05 递增到 0.95。
- 使用原版 ModLoader 加载模组翻译，运行 TypeHelper 的分类翻译、ClienteleUIManager 的商品区文本、ShowcaseHelper 的分类和选客、HandleShowcaseClient 和 AddClient。逐项核对标题、顺序、买家 ID 与 clientStack 实际内容。
- 使用游戏的引荐服务与展示柜升级控制名额。《可能是捐的》使用其内嵌访客规则。验证解锁、首日、当日已处理、同价、售价反转、普通商品竞争、旧分类缺失、重复刷新及异常恢复。
- 最后三项加装测试用过滤器，分别隐藏超梦、隐藏器官、解除过滤。通过交替安排补丁优先级验证最终进入排序的商品范围。日志中的这些用例为模拟扩展行为。
- inputs.sha256 保存程序和输入程序集指纹。检查每轮 RESULT、用例数与失败数。游戏或第三方规则有变更时，先核对原始实现再更新期望。

## 测试范围

测试不启动 Unity 客户端，不使用玩家存档。游戏和引擎的图形、时间、语言选择、随机输入及无关特性在进程内替代。模组 DLL 保持原样。使用测试商品及商店状态，按真实选客 ID 构造最小顾客，保留排队与登记逻辑。原版界面通用词显示为本地化键。未验证最终画面、完整人物对白、其他客群和整日营业。另需运行完整 Build-Verified 回归。
