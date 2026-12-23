using System.Collections.Generic;

namespace SpireLounge.Localization;

/// <summary>
/// Text for "About Me" — main language and country (#77) — and the Lounge settings that hold it. Kept apart from
/// <see cref="Strings"/> so parallel work doesn't collide in one file; <see cref="LoungeText"/> reads all tables. Same
/// rules: English is complete, "{name}" placeholders. Language and country names are not here: they come from CLDR
/// (Localization/Names, #125); "PICK.search" · "PICK.none" are the list window's.
/// </summary>
internal static class ProfileStrings
{
    public static readonly IReadOnlyDictionary<string, string> Eng = new Dictionary<string, string>
    {
        ["PROFILE.settingsTitle"] = "Lounge Settings",
        ["PROFILE.section"] = "About Me",
        ["PROFILE.hint"] = "After my name: language · flag · country only",
        ["PROFILE.language"] = "Main language",
        ["PROFILE.language.game"] = "Game language ({lang})",
        ["PROFILE.country"] = "Country",
        ["PROFILE.country.auto"] = "Steam ({code})",
        ["PROFILE.country.autoNone"] = "Steam (none)",
        ["PROFILE.country.hidden"] = "Don't show",
        ["PICK.search"] = "Find name · code",
        ["PICK.none"] = "No match",
        ["CHATSET.nameTags"] = "Language and flag after names",
        ["LIST.settings"] = "Settings",
        ["STREAM.section"] = "Streaming",
        ["STREAM.mode"] = "Streamer mode",
        ["STREAM.modeHint"] = "Room codes hidden · Copy only",
        ["HOST.newCode"] = "New Code",
        ["HOST.newCodeDone"] = "Code changed",
    };

    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ByLanguage =
        new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["kor"] = new Dictionary<string, string>
            {
                ["PROFILE.settingsTitle"] = "라운지 설정",
                ["PROFILE.section"] = "내 정보",
                ["PROFILE.hint"] = "이름 뒤 표시: 언어 · 국기 · 나라까지만",
                ["PROFILE.language"] = "주 사용 언어",
                ["PROFILE.language.game"] = "게임 언어 ({lang})",
                ["PROFILE.country"] = "국가",
                ["PROFILE.country.auto"] = "Steam ({code})",
                ["PROFILE.country.autoNone"] = "Steam (없음)",
                ["PROFILE.country.hidden"] = "표시 안 함",
                ["PICK.search"] = "이름 · 코드 찾기",
                ["PICK.none"] = "맞는 항목 없음",
                ["CHATSET.nameTags"] = "이름 옆에 언어 · 국기",
                ["LIST.settings"] = "설정",
                ["STREAM.section"] = "방송",
                ["STREAM.mode"] = "스트리머 모드",
                ["STREAM.modeHint"] = "방 코드 가림 · 복사로만",
                ["HOST.newCode"] = "새 코드",
                ["HOST.newCodeDone"] = "코드 바뀜",
            },
            ["zhs"] = new Dictionary<string, string>
            {
                ["PROFILE.settingsTitle"] = "大厅设置",
                ["PROFILE.section"] = "我的信息",
                ["PROFILE.hint"] = "名字后显示：语言 · 国旗 · 仅国家",
                ["PROFILE.language"] = "主要语言",
                ["PROFILE.language.game"] = "游戏语言（{lang}）",
                ["PROFILE.country"] = "国家/地区",
                ["PROFILE.country.auto"] = "Steam（{code}）",
                ["PROFILE.country.autoNone"] = "Steam（无）",
                ["PROFILE.country.hidden"] = "不显示",
                ["PICK.search"] = "查找名称 · 代码",
                ["PICK.none"] = "无匹配项",
                ["CHATSET.nameTags"] = "名字后显示语言和旗帜",
                ["LIST.settings"] = "设置",
                ["STREAM.section"] = "直播",
                ["STREAM.mode"] = "主播模式",
                ["STREAM.modeHint"] = "隐藏房间码 · 仅复制",
                ["HOST.newCode"] = "新代码",
                ["HOST.newCodeDone"] = "代码已更换",
            },
            ["jpn"] = new Dictionary<string, string>
            {
                ["PROFILE.settingsTitle"] = "ラウンジ設定",
                ["PROFILE.section"] = "自分の情報",
                ["PROFILE.hint"] = "名前の後に表示: 言語 · 国旗 · 国のみ",
                ["PROFILE.language"] = "メイン言語",
                ["PROFILE.language.game"] = "ゲームの言語（{lang}）",
                ["PROFILE.country"] = "国・地域",
                ["PROFILE.country.auto"] = "Steam（{code}）",
                ["PROFILE.country.autoNone"] = "Steam（なし）",
                ["PROFILE.country.hidden"] = "表示しない",
                ["PICK.search"] = "名前 · コードで検索",
                ["PICK.none"] = "該当なし",
                ["CHATSET.nameTags"] = "名前の後ろに言語と旗",
                ["LIST.settings"] = "設定",
                ["STREAM.section"] = "配信",
                ["STREAM.mode"] = "配信者モード",
                ["STREAM.modeHint"] = "ルームコード非表示 · コピーのみ",
                ["HOST.newCode"] = "新しいコード",
                ["HOST.newCodeDone"] = "コード変更済み",
            },
            // #94: the other game languages, one file each (Localization/Languages).
            ["zht"] = Zht.Profile,
            ["deu"] = Deu.Profile,
            ["esp"] = Esp.Profile,
            ["spa"] = Spa.Profile,
            ["fra"] = Fra.Profile,
            ["ind"] = Ind.Profile,
            ["ita"] = Ita.Profile,
            ["pol"] = Pol.Profile,
            ["ptb"] = Ptb.Profile,
            ["rus"] = Rus.Profile,
            ["tha"] = Tha.Profile,
            ["tur"] = Tur.Profile,
        };
}
