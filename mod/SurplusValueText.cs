using System;

namespace BraindanceExpansion
{
    internal static class SurplusValueText
    {
        internal static string L(string key, params object[] args)
        {
            var locale = LocHelper.GetCurrentLocaleCode();
            return ForLocale(locale, key, args);
        }

        // Use the game's loaded CSV tables for any locale, including community packs.
        // A missing or malformed optional translation must not interrupt the story.
        internal static string ForLocale(string locale, string key, params object[] args)
        {
            string localizedKey = "story_sv_" + key;
            var loaded = ModLoader.Mods.Find(mod => mod.Manifest.ID == ExpansionMod.Id);
            if (!string.IsNullOrEmpty(locale) && loaded != null &&
                loaded.Localization.TryGetValue(locale, out var table) &&
                table.TryGetValue(localizedKey, out var translated) &&
                !string.IsNullOrWhiteSpace(translated))
            {
                try { return args.Length == 0 ? translated : string.Format(translated, args); }
                catch (FormatException) { /* Fall back to the original dialogue. */ }
            }
            bool zh = locale?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true;
            string value = Common(key, zh) ?? SurplusValueShopping.Text(key, zh) ?? SurplusValueRecording.Text(key, zh) ??
                SurplusValueSeller.Text(key, zh) ?? SurplusValueOfficer.Text(key, zh) ?? SurplusValueReturn.Text(key, zh) ?? key;
            return args.Length == 0 ? value : string.Format(value, args);
        }

        private static string? Common(string key, bool zh) => key switch
        {
            "mia" => zh ? "米娅" : "Mia",
            "resident" => zh ? "下层区居民" : "Lower District Resident",
            "nails" => zh ? "钉子" : "Nails",
            "estimate" => zh ? "你收二手的机械手吗？我指的是我正在用的这一只。\n我的房东提高了租金。\n他非常体贴，给了我一个星期来决定要不要搬出去。" : "Do you buy second-hand mechanical hands?\nI mean the one I'm using right now.\nMy landlord raised the rent. He's been very considerate. He gave me a week to decide whether to move out.",
            "estimate_retry" => zh ? "需要再看一看吗？" : "Do you need another look?",
            "estimate_again" => zh ? "让我再看一眼。" : "Let me take another look.",
            "estimate_decline" => zh ? "抱歉，我估不准。" : "Sorry, I can't give you an estimate.",
            "quote0" => zh ? "只有这么点吗？\n安装它的时候，我可付了整整八百信用点。" : "Is that all? I paid eight hundred credits just to have it fitted.",
            "quote1" => zh ? "还差一点。也许房东愿意再等几天。" : "I'm still a little short. Maybe the landlord will wait a few more days.",
            "quote2" => zh ? "一百六十。这也太正好了...算了。" : "One hundred and sixty. That's exactly... Never mind.",
            "quote3" => zh ? "那么，至少这个月的房租有着落了。" : "Well, that would cover this month's rent, at least.",
            "quote4" => zh ? "真的吗？太好了，有这笔钱我还可以换一些食物。" : "Really? That's wonderful. I'd even have enough left for some food.",
            "estimate_end" => zh ? "我想我得再考虑一下。\n如果我卖掉它，我就不能再出舱工作了。" : "I'll have to think about it. If I sell it, I won't be able to work outside the station.",
            "listen" => zh ? "听一听" : "Listen",
            "voice" => zh ? "录制开始前，\n可以听到一个女人的声音。\n这个声音听起来很熟悉。" : "A woman speaks just before the recording starts. Her voice sounds familiar.",
            "clip" => zh ? "对不起。\n已经过了一个小时了。\n我现在可以起来了吗？" : "Excuse me. It's been an hour.\nCan I get up now?",
            "clip_noise" => zh ? "[...接下来的内容都是杂音了]" : "[...The rest is just static.]",
            "recognize" => zh ? "这好像是米娅的声音。" : "That sounds like Mia.",
            "hint" => zh ? "也许我应该让治安部的人\n看看这个超梦。" : "Maybe I should show this braindance to someone from Security.",
            "warning" => zh ? "垃圾站发现残缺尸体" : "Mutilated body found at waste station",
            "warning_body" => zh
                ? "昨日，一名拾荒者在本扇区的垃圾站发现了一具残缺的尸体。死者的脑部已被烧毁，身份尚未查明。治安局怀疑，死者生前曾被用于非法录制超梦。\n治安局提醒市民注意人身安全，切勿收购来历不明的黑超梦。如发现疑似黑超梦的磁盘，请立即联系治安局，协助调查。"
                : "A scavenger found a mutilated body at a waste station in this sector yesterday. The victim's brain had been burned out. The victim has yet to be identified. Security suspects the victim was used to record an illegal braindance before death.\nSecurity urges residents to take precautions and avoid buying black braindances of unknown origin. If you suspect a disc contains a black braindance, contact Security immediately to assist with the investigation.",
            "rescue" => zh ? "治安部捣毁黑超梦窝点" : "Security uncovers illegal braindance studio in freight district",
            "rescue_body" => zh ? "昨日，治安部在货运区的一间废弃诊所内解救了数名失踪人员，抓获了正在进行非法超梦录制和活体解剖的帮派分子。此前，一名涉嫌出售黑超梦的男子在本扇区被捕。\n现场发现了准备出售的人体器官和义体。治安部认为，部分受害者在器官被摘取时仍然活着。整个过程被录制成超梦出售。" : "Yesterday, Security rescued several missing people from a disused clinic in the freight district. Gang members were caught recording illegal braindances and performing vivisections. A suspected black braindance seller was arrested in this sector earlier.\nOfficers found organs and prosthetics ready for sale. Some victims are believed to have been alive when their organs were removed. The process was recorded and sold as a braindance.",
            "missing" => zh ? "垃圾倾倒场发现数具残缺的尸体" : "Mutilated bodies discovered at waste dump",
            "missing_body" => zh ? "几名拾荒者在垃圾倾倒场发现了数具残缺的尸体。大部分器官和所有可以拆卸的义体都已被取走，面目全非几乎不可辨认。\n经调查，其中一名死者已被确认为货运区的临时工。其余死者的身份仍在调查中。" : "Scavengers found several mutilated bodies at the waste dump. Most of the organs and all removable prosthetics were gone. The victims were almost unrecognizable.\nOne victim has been identified as a temporary worker in the freight district. The others have yet to be identified.",
            _ => null
        };
    }
}
