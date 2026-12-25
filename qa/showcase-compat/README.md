# 展示柜与灯牌联合回归

使用本机游戏的 Mono 和 Harmony，在独立进程中加载两个模组。需要 Windows x64、.NET 10 SDK、64 位 Python 3、包含 Data 目录的超梦运行包和灯牌 DLL。测试不启动游戏，不读取玩家存档，不修改游戏或模组文件。输出默认位于本工作树 stage 下的独立目录，嵌入式 Mono 需要纯 ASCII 的测试程序路径。

在项目根目录运行，替换示例中的本地路径。

    & ".\qa\showcase-compat\Test-Showcase.ps1" -GameRoot "D:\Games\Probably Stolen" -ExpansionDll "C:\Lab\braindance_expansion\BraindanceExpansion.dll" -BillboardDll "C:\Lab\PawnshopBillboards.Mod.dll" -Python "C:\Python312\python.exe" -OutputDirectory "C:\Lab\showcase-results"

第一次只启用超梦，之后分别验证超梦先加载、灯牌先加载、灯牌载入前查询过展示柜、旧缓存保护无法使用。每项都在新进程内执行。对照旧包时加上 -Baseline，可跳过只适用于新版的保护失效试验。旧包不符合预期时脚本仍返回失败，保留各组日志。

## 核对要点

- 两个模组的相关补丁由 Harmony 安装到游戏方法。通过原版 GetDisplayCaseType、GetTypesByValue、CreateClientByStockType、GetDisplayCaseCustomer、HandleShowcaseClient 和 AddClient 验证展示、选客、入队。
- 对照两种变化路径。正常路径实际调用 GameGridInventory.UncheckedAccept 和 Expel，验证增删回调中的 UI。故障注入直接替换测试集合，使缓存落后于实体柜。它验证已知失效状态的恢复能力，不衡量玩家遇到它的频率。
- BB 为第三方读取返回的物品数，包含灯牌。shelf 为实体柜商品数。输出中的 type_braindance_expansion_media 是界面查找的超梦分类键。普通超梦按原版名额截断，同价时原版在前。
- 独立测试环境没有 Unity 图形引擎。内存中替代颜色、帧号、渲染及语言表，截取顾客群体的商品区文本。显式指定商店吸引力及名额，关闭无关特性和人物装饰工厂，按原始选客 ID 创建最小顾客。测试不覆盖最终画面、随机客群区、全部模组组合及整天的顾客生成。
- 正式运行包不包含这些工具。任何兼容性修改都需要另跑完整 Build-Verified 回归。
