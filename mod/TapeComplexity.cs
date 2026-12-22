using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    // A tape is scored from its inputs; a job saves the resulting target independently.
    internal static class TapeComplexity
    {
        // Configured maxima stay under this even with 4x tracker removal.
        internal const int MaxJobWorkload = 4000000;
        internal static int Workload(int complexity)
        {
            int percent = Balance.Int("machines.workload_percent", 150, 1, 1000, "两台机器的新任务工作量倍率（%，150 即复杂度 × 1.5）；结果向上取整，不重算正在进行的任务。");
            return (Math.Max(1, complexity) * percent + 99) / 100;
        }

        internal static int Score(Tape tape) => tape.Score();

        internal static int CalculateScore(Tape tape)
        {
            if (tape.Role == TapeRole.Blank) return 0;
            var content = tape.Content;
            int expandedEditPoints = 0;
            foreach (var edit in ExpandedTraits.Edits)
                if (content.HasEdit(edit.Kind)) expandedEditPoints += ExpandedTraits.EditComplexity(edit.Kind);
            if (!content.RecordedPrimaryBase.HasValue) return tape.Complexity + expandedEditPoints;
            int points = Theme(content.PrimaryTheme, content.RecordedPrimaryBase.Value, tape.Complexity) + expandedEditPoints;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in content.ExtraContent)
                if (seen.Add(id)) points += Trait(id);
            foreach (var id in content.Faults)
                if (seen.Add(id)) points += Trait(id);
            foreach (var edit in PersistedEdits)
                if (content.HasEdit(edit)) points += Edit(edit);
            points += content.Rental switch
            {
                RentalMode.Standard => Balance.Int("complexity.edit.rental", 0, 0, 1000, "出租芯片状态对显示复杂度的影响；只影响复杂度，不改租金。"),
                RentalMode.Tracked => Balance.Int("complexity.edit.tracked_rental", 0, 0, 1000, "追踪出租芯片状态对显示复杂度的影响；与普通出租状态互斥。"),
                _ => 0
            };
            return Math.Max(Balance.Int("complexity.minimum", 1, 1, 1000, "有题材的超梦显示复杂度下限；空白盘不显示复杂度。"), points);
        }

        internal static int Theme(string id, int recordedBase, int fallback)
        {
            switch (id)
            {
                case "vacation":
                    int low = Balance.Int("complexity.theme.vacation_low", 2, 0, 1000, "度假题材低档复杂度，对应已保存底价 100 信用点或更低。");
                    int high = Balance.Int("complexity.theme.vacation_high", 8, 0, 1000, "度假题材高档复杂度，对应已保存底价 500 信用点或更高。");
                    return low + (Math.Max(low, high) - low) * (Math.Min(500, Math.Max(100, recordedBase)) - 100) / 400;
                case "sex": return Balance.Int("complexity.theme.sex", 10, 0, 1000, "主类「性」给物品显示的复杂度点数。");
                case "luxury-life": return Balance.Int("complexity.theme.luxury-life", 9, 0, 1000, "主类「亿万富翁的一天」给物品显示的复杂度点数。");
                case "real-meat-feast": return Balance.Int("complexity.theme.real-meat-feast", 5, 0, 1000, "主类「吃天然牛排」给物品显示的复杂度点数。");
                case "food": return Balance.Int("complexity.theme.food", 5, 0, 1000, "主类「美食」给物品显示的复杂度点数。");
                case "barefoot-snow": return Balance.Int("complexity.theme.barefoot-snow", 2, 0, 1000, "主类「真实雪地踩踏体验」给物品显示的复杂度点数。");
                case "shopping": return Balance.Int("complexity.theme.shopping", 2, 0, 1000, "主类「购物」给物品显示的复杂度点数。");
                case "romance": return Balance.Int("complexity.theme.romance", 3, 0, 1000, "主类「恋爱」给物品显示的复杂度点数。");
                case "arena-headliner": return Balance.Int("complexity.theme.arena-headliner", 6, 0, 1000, "主类「万人舞台演唱」给物品显示的复杂度点数。");
                case "performance": return Balance.Int("complexity.theme.performance", 6, 0, 1000, "主类「演出」给物品显示的复杂度点数。");
                case "star-date": return Balance.Int("complexity.theme.star-date", 4, 0, 1000, "主类「和明星约会」给物品显示的复杂度点数。");
                case "celebrity-social": return Balance.Int("complexity.theme.celebrity-social", 4, 0, 1000, "主类「名人社交」给物品显示的复杂度点数。");
                case "sky-banquet": return Balance.Int("complexity.theme.sky-banquet", 2, 0, 1000, "主类「上层区私人派对」给物品显示的复杂度点数。");
                case "party": return Balance.Int("complexity.theme.party", 2, 0, 1000, "主类「派对」给物品显示的复杂度点数。");
                case "dynasty-wedding": return Balance.Int("complexity.theme.dynasty-wedding", 2, 0, 1000, "主类「世纪婚礼」给物品显示的复杂度点数。");
                case "interview": return Balance.Int("complexity.theme.interview", 2, 0, 1000, "主类「访谈」给物品显示的复杂度点数。");
                case "extreme-sports": return Balance.Int("complexity.theme.extreme-sports", 5, 0, 1000, "主类「极限运动」给物品显示的复杂度点数。");
                case "racing": return Balance.Int("complexity.theme.racing", 5, 0, 1000, "主类「赛车」给物品显示的复杂度点数。");
                case "combat-sports": return Balance.Int("complexity.theme.combat-sports", 5, 0, 1000, "主类「格斗」给物品显示的复杂度点数。");
                case "diving": return Balance.Int("complexity.theme.diving", 5, 0, 1000, "主类「潜水」给物品显示的复杂度点数。");
                case "space-exploration": return Balance.Int("complexity.theme.space-exploration", 5, 0, 1000, "主类「太空探索」给物品显示的复杂度点数。");
                case "space-racing": return Balance.Int("complexity.theme.space-racing", 5, 0, 1000, "主类「太空竞速」给物品显示的复杂度点数。");
                case "spaceship-piloting": return Balance.Int("complexity.theme.spaceship-piloting", 4, 0, 1000, "主类「飞船驾驶」给物品显示的复杂度点数。");
                case "orbital-drop": return Balance.Int("complexity.theme.orbital-drop", 4, 0, 1000, "主类「从太空跳伞」给物品显示的复杂度点数。");
                case "emergency-rescue": return Balance.Int("complexity.theme.emergency-rescue", 4, 0, 1000, "主类「应急救援」给物品显示的复杂度点数。");
                case "whale-swim": return Balance.Int("complexity.theme.whale-swim", 4, 0, 1000, "主类「和鲸鱼一起游泳」给物品显示的复杂度点数。");
                case "sight-restored": return Balance.Int("complexity.theme.sight-restored", 4, 0, 1000, "主类「重获光明」给物品显示的复杂度点数。");
                case "medical": return Balance.Int("complexity.theme.medical", 4, 0, 1000, "主类「医疗」给物品显示的复杂度点数。");
                case "cyberflight": return Balance.Int("complexity.theme.cyberflight", 4, 0, 1000, "主类「军用义体飞行」给物品显示的复杂度点数。");
                case "cyberware-modification": return Balance.Int("complexity.theme.cyberware-modification", 4, 0, 1000, "主类「义体改装」给物品显示的复杂度点数。");
                case "dual-body": return Balance.Int("complexity.theme.dual-body", 4, 0, 1000, "主类「同时操控两具身体」给物品显示的复杂度点数。");
                case "scientific-experiment": return Balance.Int("complexity.theme.scientific-experiment", 4, 0, 1000, "主类「科研实验」给物品显示的复杂度点数。");
                case "lucid-dream": return Balance.Int("complexity.theme.lucid-dream", 3, 0, 1000, "主类「清醒梦」给物品显示的复杂度点数。");
                case "dream": return Balance.Int("complexity.theme.dream", 3, 0, 1000, "主类「梦境」给物品显示的复杂度点数。");
                case "murder": return Balance.Int("complexity.theme.murder", 20, 0, 1000, "主类「杀人」给物品显示的复杂度点数。");
                case "cyberware-rampage": return Balance.Int("complexity.theme.cyberware-rampage", 20, 0, 1000, "主类「义体暴走」给物品显示的复杂度点数。");
                case "assault": return Balance.Int("complexity.theme.assault", 20, 0, 1000, "主类「袭击」给物品显示的复杂度点数。");
                case "buried-alive": return Balance.Int("complexity.theme.buried-alive", 20, 0, 1000, "主类「被活埋」给物品显示的复杂度点数。");
                case "kidnapping": return Balance.Int("complexity.theme.kidnapping", 20, 0, 1000, "主类「绑架」给物品显示的复杂度点数。");
                case "torture": return Balance.Int("complexity.theme.torture", 20, 0, 1000, "主类「酷刑」给物品显示的复杂度点数。");
                case "brain-in-a-vat": return Balance.Int("complexity.theme.brain-in-a-vat", 20, 0, 1000, "主类「大脑离体」给物品显示的复杂度点数。");
                case "illegal-human-experiment": return Balance.Int("complexity.theme.illegal-human-experiment", 20, 0, 1000, "主类「非法人体实验」给物品显示的复杂度点数。");
                case "prison-break": return Balance.Int("complexity.theme.prison-break", 15, 0, 1000, "主类「越狱」给物品显示的复杂度点数。");
                case "smuggling": return Balance.Int("complexity.theme.smuggling", 15, 0, 1000, "主类「走私」给物品显示的复杂度点数。");
                case "drug-use": return Balance.Int("complexity.theme.drug-use", 15, 0, 1000, "主类「吸毒」给物品显示的复杂度点数。");
                case "drug-trade": return Balance.Int("complexity.theme.drug-trade", 15, 0, 1000, "主类「毒品交易」给物品显示的复杂度点数。");
                case "black-market-body": return Balance.Int("complexity.theme.black-market-body", 15, 0, 1000, "主类「更换肉体」给物品显示的复杂度点数。");
                case "organ-trade": return Balance.Int("complexity.theme.organ-trade", 15, 0, 1000, "主类「器官交易」给物品显示的复杂度点数。");
                case "robbery": return Balance.Int("complexity.theme.robbery", 12, 0, 1000, "主类「抢劫」给物品显示的复杂度点数。");
                case "high-rise-infiltration": return Balance.Int("complexity.theme.high-rise-infiltration", 12, 0, 1000, "主类「偷窥」给物品显示的复杂度点数。");
                case "theft": return Balance.Int("complexity.theme.theft", 12, 0, 1000, "主类「盗窃」给物品显示的复杂度点数。");
                case "arson": return Balance.Int("complexity.theme.arson", 12, 0, 1000, "主类「纵火」给物品显示的复杂度点数。");
                case "neural-overclock": return Balance.Int("complexity.theme.neural-overclock", 12, 0, 1000, "主类「神经超频」给物品显示的复杂度点数。");
                case "blast-survivor": return Balance.Int("complexity.theme.blast-survivor", 12, 0, 1000, "主类「爆心生还」给物品显示的复杂度点数。");
                case "explosive-damage": return Balance.Int("complexity.theme.explosive-damage", 12, 0, 1000, "主类「爆破破坏」给物品显示的复杂度点数。");
                case "eye-hijack": return Balance.Int("complexity.theme.eye-hijack", 10, 0, 1000, "主类「偷看别人的视野」给物品显示的复杂度点数。");
                case "covert-filming": return Balance.Int("complexity.theme.covert-filming", 10, 0, 1000, "主类「隐私偷拍」给物品显示的复杂度点数。");
                case "memory-intrusion": return Balance.Int("complexity.theme.memory-intrusion", 10, 0, 1000, "主类「窃取他人记忆」给物品显示的复杂度点数。");
                case "identity-theft": return Balance.Int("complexity.theme.identity-theft", 10, 0, 1000, "主类「身份窃取」给物品显示的复杂度点数。");
                case "animal-senses": return Balance.Int("complexity.theme.animal-senses", 13, 0, 1000, "主类「动物感官」给物品显示的复杂度点数。");
                case "horror": return Balance.Int("complexity.theme.horror", 13, 0, 1000, "主类「恐怖」给物品显示的复杂度点数。");
                case "near-death-experience": return Balance.Int("complexity.theme.near-death-experience", 13, 0, 1000, "主类「临死前的感受」给物品显示的复杂度点数。");
                case "taboo-sexual-experience": return Balance.Int("complexity.theme.taboo-sexual-experience", 13, 0, 1000, "主类「猎奇性体验」给物品显示的复杂度点数。");
                case "tower-cleaning": return Balance.Int("complexity.theme.tower-cleaning", 3, 0, 1000, "主类「舱外换灯」给物品显示的复杂度点数。");
                case "train-surfing": return Balance.Int("complexity.theme.train-surfing", 5, 0, 1000, "主类「扒火车」给物品显示的复杂度点数。");
                case "scrap-eva": return Balance.Int("complexity.theme.scrap-eva", 9, 0, 1000, "主类「太空拆船」给物品显示的复杂度点数。");
                case "flooded-tunnels": return Balance.Int("complexity.theme.flooded-tunnels", 5, 0, 1000, "主类「下水道潜水」给物品显示的复杂度点数。");
                case "pit-fight": return Balance.Int("complexity.theme.pit-fight", 6, 0, 1000, "主类「打黑拳」给物品显示的复杂度点数。");
                case "prosthetic-trial": return Balance.Int("complexity.theme.prosthetic-trial", 5, 0, 1000, "主类「安装廉价义肢」给物品显示的复杂度点数。");
                case "pressure-loss-test": return Balance.Int("complexity.theme.pressure-loss-test", 6, 0, 1000, "主类「在失压舱里坚持一分钟」给物品显示的复杂度点数。");
                case "mine-blast": return Balance.Int("complexity.theme.mine-blast", 6, 0, 1000, "主类「矿井爆破」给物品显示的复杂度点数。");
                case "tear-gas": return Balance.Int("complexity.theme.tear-gas", 4, 0, 1000, "主类「被催泪瓦斯喷脸」给物品显示的复杂度点数。");
                case "furnace-shift": return Balance.Int("complexity.theme.furnace-shift", 4, 0, 1000, "主类「熔炉出钢」给物品显示的复杂度点数。");
                case "awake-surgery": return Balance.Int("complexity.theme.awake-surgery", 7, 0, 1000, "主类「无麻醉手术」给物品显示的复杂度点数。");
                case "live-grid": return Balance.Int("complexity.theme.live-grid", 7, 0, 1000, "主类「带电抢修」给物品显示的复杂度点数。");
                case "loan-shark-chase": return Balance.Int("complexity.theme.loan-shark-chase", 4, 0, 1000, "主类「被高利贷追债」给物品显示的复杂度点数。");
                case "courier-run": return Balance.Int("complexity.theme.courier-run", 4, 0, 1000, "主类「高架送货竞速」给物品显示的复杂度点数。");
                case "paid-drug-trial": return Balance.Int("complexity.theme.paid-drug-trial", 6, 0, 1000, "主类「给药厂试药」给物品显示的复杂度点数。");
                case "gravity-test": return Balance.Int("complexity.theme.gravity-test", 8, 0, 1000, "主类「高重力测试」给物品显示的复杂度点数。");
                case "space-yacht": return Balance.Int("complexity.theme.space-yacht", 8, 0, 1000, "主类「私人太空游艇」给物品显示的复杂度点数。");
                case "zero-g-pool": return Balance.Int("complexity.theme.zero-g-pool", 7, 0, 1000, "主类「零重力泳池」给物品显示的复杂度点数。");
                case "penthouse": return Balance.Int("complexity.theme.penthouse", 7, 0, 1000, "主类「顶层豪宅」给物品显示的复杂度点数。");
                case "private-beach": return Balance.Int("complexity.theme.private-beach", 7, 0, 1000, "主类「私人海滩」给物品显示的复杂度点数。");
                case "supercar-test-drive": return Balance.Int("complexity.theme.supercar-test-drive", 8, 0, 1000, "主类「超跑试驾」给物品显示的复杂度点数。");
                case "royal-banquet": return Balance.Int("complexity.theme.royal-banquet", 8, 0, 1000, "主类「皇室晚宴」给物品显示的复杂度点数。");
                case "first-class-flight": return Balance.Int("complexity.theme.first-class-flight", 8, 0, 1000, "主类「头等舱星际旅行」给物品显示的复杂度点数。");
                case "private-concert": return Balance.Int("complexity.theme.private-concert", 8, 0, 1000, "主类「私人演唱会」给物品显示的复杂度点数。");
                case "paradise-resort": return Balance.Int("complexity.theme.paradise-resort", 10, 0, 1000, "主类「人造天堂度假村」给物品显示的复杂度点数。");
                case "premium-cyberware": return Balance.Int("complexity.theme.premium-cyberware", 9, 0, 1000, "主类「顶级义体试用」给物品显示的复杂度点数。");
                default: return fallback;
            }
        }

        internal static int Trait(string id)
        {
            switch (id)
            {
                case "single-pov": return Balance.Int("complexity.trait.single-pov", 1, -1000, 1000, "词条「单人视角」给物品显示的复杂度点数，可填负数。");
                case "dual-pov": return Balance.Int("complexity.trait.dual-pov", 3, -1000, 1000, "词条「双人视角」给物品显示的复杂度点数，可填负数。");
                case "heavy-gore": return Balance.Int("complexity.trait.heavy-gore", 4, -1000, 1000, "词条「重度血腥」给物品显示的复杂度点数，可填负数。");
                case "celebrity-recording": return Balance.Int("complexity.trait.celebrity-recording", 3, -1000, 1000, "词条「名人实录」给物品显示的复杂度点数，可填负数。");
                case "high-picture-quality": return Balance.Int("complexity.trait.high-picture-quality", 2, -1000, 1000, "词条「高画质」给物品显示的复杂度点数，可填负数。");
                case "clear-audio": return Balance.Int("complexity.trait.clear-audio", 2, -1000, 1000, "词条「清晰音频」给物品显示的复杂度点数，可填负数。");
                case "well-known": return Balance.Int("complexity.trait.well-known", 1, -1000, 1000, "词条「知名」给物品显示的复杂度点数，可填负数。");
                case "olfactory-data": return Balance.Int("complexity.trait.olfactory-data", 5, -1000, 1000, "词条「嗅觉信息」给物品显示的复杂度点数，可填负数。");
                case "low-picture-quality": return Balance.Int("complexity.trait.low-picture-quality", -1, -1000, 1000, "词条「低画质」给物品显示的复杂度点数，可填负数。");
                case "noise": return Balance.Int("complexity.trait.noise", -1, -1000, 1000, "词条「噪音」给物品显示的复杂度点数，可填负数。");
                case "rough-cut": return Balance.Int("complexity.trait.rough-cut", -2, -1000, 1000, "词条「粗糙剪辑」给物品显示的复杂度点数，可填负数。");
                case "poor-quality": return Balance.Int("complexity.trait.poor-quality", -3, -1000, 1000, "词条「劣质」给物品显示的复杂度点数，可填负数。");
                case "luxury-item": return Balance.Int("complexity.trait.luxury-item", 0, -1000, 1000, "词条「奢侈品」给物品显示的复杂度点数，可填负数。");
                default: return ExpandedTraits.ExtraComplexity(id);
            }
        }

        private static readonly EditKind[] PersistedEdits =
        {
            EditKind.Denoise,
            EditKind.Mosaic,
            EditKind.Stabilization,
            EditKind.Dolby,
            EditKind.PremiumEdit,
            EditKind.ExplicitAdvertising,
            EditKind.HiddenAdvertising,
            EditKind.BiancaStyle,
        };

        // Existing service actions keep their current timing. Supplemental chips add their own
        // complexity when selected, before it becomes part of the finished recording.
        internal static int OperationComplexity(EditKind edit) => ExpandedTraits.EditComplexity(edit);

        internal static int Edit(EditKind edit)
        {
            switch (edit)
            {
                case EditKind.Denoise: return Balance.Int("complexity.edit.Denoise", 1, 0, 1000, "已应用的剪辑「降噪」给物品显示的复杂度点数。");
                case EditKind.Mosaic: return Balance.Int("complexity.edit.Mosaic", 0, 0, 1000, "已应用的剪辑「马赛克」给物品显示的复杂度点数。");
                case EditKind.Stabilization: return Balance.Int("complexity.edit.Stabilization", 1, 0, 1000, "已应用的剪辑「稳像」给物品显示的复杂度点数。");
                case EditKind.Dolby: return Balance.Int("complexity.edit.Dolby", 3, 0, 1000, "已应用的剪辑「杜比音频」给物品显示的复杂度点数。");
                case EditKind.PremiumEdit: return Balance.Int("complexity.edit.PremiumEdit", 3, 0, 1000, "已应用的剪辑「优质剪辑」给物品显示的复杂度点数。");
                case EditKind.ExplicitAdvertising: return Balance.Int("complexity.edit.ExplicitAdvertising", 0, 0, 1000, "已应用的剪辑「显示广告」给物品显示的复杂度点数。");
                case EditKind.HiddenAdvertising: return Balance.Int("complexity.edit.HiddenAdvertising", 0, 0, 1000, "已应用的剪辑「隐蔽植入」给物品显示的复杂度点数。");
                case EditKind.BiancaStyle: return Balance.Int("complexity.edit.BiancaStyle", 4, 0, 1000, "已应用的剪辑「比安卡风格」给物品显示的复杂度点数。");
                default: return ExpandedTraits.EditComplexity(edit);
            }
        }
    }
}
