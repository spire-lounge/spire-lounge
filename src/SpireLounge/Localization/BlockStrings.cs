using System.Collections.Generic;

namespace SpireLounge.Localization;

/// <summary>
/// Text for the name menu, keeping blocked people out of rooms and the "Blocked People" window (#72). Kept apart from
/// <see cref="Strings"/> so parallel work doesn't collide in one file; <see cref="LoungeText"/> reads all tables. Same
/// rules: English is complete, "{name}" placeholders. Three dots, never "…": the game's fonts draw that as two (test-029).
/// </summary>
internal static class BlockStrings
{
    public static readonly IReadOnlyDictionary<string, string> Eng = new Dictionary<string, string>
    {
        // The name menu
        ["MENU.tip"] = "Profile · add friend · block",
        ["MENU.open"] = "Options",
        ["MENU.viewRoom"] = "View Room",
        ["MENU.profile"] = "Steam Profile",
        ["MENU.addFriend"] = "Add Friend",
        ["MENU.kick"] = "Send Away",
        ["MENU.kickBlock"] = "Send Away + Block",
        ["MENU.block"] = "Block",
        ["MENU.unblock"] = "Unblock",
        ["MENU.steamBlocked"] = "Blocked on Steam",
        ["MENU.copy"] = "Copy Name",
        ["MENU.hostHint"] = "Name → send away · block",

        // Blocking
        ["BLOCK.what"] = "Rooms and chat hidden · can't join your rooms",
        ["BLOCK.refusedTitle"] = "Can't Join",
        ["BLOCK.refused"] = "Not joinable now",
        ["BLOCK.hostNotice"] = "{name} refused · blocked",

        // The "Blocked People" window
        ["BLOCK.sortNewest"] = "Sort: Newest",
        ["BLOCK.sortName"] = "Sort: Name",
        ["BLOCK.steam"] = "Blocked on Steam",
        ["BLOCK.steamHint"] = "Blocked in Steam · unblock in Steam (Friends → Blocked)",
        ["BLOCK.steamOnly"] = "Unblock in Steam",
        ["BLOCK.whenUnknown"] = "Before 0.24",
        ["BLOCK.from.detail"] = "Room detail",
        ["BLOCK.from.chat"] = "Chat",
        ["BLOCK.from.kick"] = "Sent away",
        ["BLOCK.from.old"] = "Hidden hosts",
        ["BLOCK.from.recent"] = "Recent players",
        ["BLOCK.from.lobby"] = "Waiting room",
        ["BLOCK.from.host"] = "Hosting settings",
        ["BLOCK.from.unknown"] = "Lounge",

        // Chat settings: the corner option is for runs (the waiting room has its own place, #72)
        ["CHATSET.cornerHint"] = "Runs only · waiting room: placed by itself",
    };

    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ByLanguage =
        new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["kor"] = new Dictionary<string, string>
            {
                ["MENU.tip"] = "프로필 · 친구 추가 · 차단",
                ["MENU.open"] = "메뉴",
                ["MENU.viewRoom"] = "방 보기",
                ["MENU.profile"] = "Steam 프로필",
                ["MENU.addFriend"] = "친구 추가",
                ["MENU.kick"] = "내보내기",
                ["MENU.kickBlock"] = "내보내고 차단",
                ["MENU.block"] = "차단",
                ["MENU.unblock"] = "차단 풀기",
                ["MENU.steamBlocked"] = "Steam에서 차단함",
                ["MENU.copy"] = "이름 복사",
                ["MENU.hostHint"] = "이름 → 내보내기 · 차단",

                ["BLOCK.what"] = "방 · 채팅 숨김 · 내 방 입장 막음",
                ["BLOCK.refusedTitle"] = "입장 불가",
                ["BLOCK.refused"] = "지금 입장 불가",
                ["BLOCK.hostNotice"] = "{name} 입장 거절 · 차단한 사람",

                ["BLOCK.sortNewest"] = "정렬: 최근 순",
                ["BLOCK.sortName"] = "정렬: 이름 순",
                ["BLOCK.steam"] = "Steam에서 차단",
                ["BLOCK.steamHint"] = "Steam 차단 · 풀기: Steam (친구 → 차단)",
                ["BLOCK.steamOnly"] = "Steam에서 풀기",
                ["BLOCK.whenUnknown"] = "0.24 이전",
                ["BLOCK.from.detail"] = "방 상세",
                ["BLOCK.from.chat"] = "채팅",
                ["BLOCK.from.kick"] = "내보냄",
                ["BLOCK.from.old"] = "숨긴 호스트",
                ["BLOCK.from.recent"] = "최근 함께한 사람",
                ["BLOCK.from.lobby"] = "대기실",
                ["BLOCK.from.host"] = "호스팅 설정",
                ["BLOCK.from.unknown"] = "라운지",

                ["CHATSET.cornerHint"] = "런에서만 · 대기실은 자동 자리",
            },
            ["zhs"] = new Dictionary<string, string>
            {
                ["MENU.tip"] = "资料 · 加好友 · 屏蔽",
                ["MENU.open"] = "菜单",
                ["MENU.viewRoom"] = "查看房间",
                ["MENU.profile"] = "Steam 个人资料",
                ["MENU.addFriend"] = "添加好友",
                ["MENU.kick"] = "请出房间",
                ["MENU.kickBlock"] = "请出并屏蔽",
                ["MENU.block"] = "屏蔽",
                ["MENU.unblock"] = "取消屏蔽",
                ["MENU.steamBlocked"] = "已在 Steam 屏蔽",
                ["MENU.copy"] = "复制名字",
                ["MENU.hostHint"] = "点名字 → 请出 · 屏蔽",

                ["BLOCK.what"] = "隐藏房间和聊天 · 不能加入你的房间",
                ["BLOCK.refusedTitle"] = "无法加入",
                ["BLOCK.refused"] = "暂时无法加入",
                ["BLOCK.hostNotice"] = "{name} 被拒 · 已屏蔽",

                ["BLOCK.sortNewest"] = "排序：最近",
                ["BLOCK.sortName"] = "排序：名字",
                ["BLOCK.steam"] = "已在 Steam 屏蔽",
                ["BLOCK.steamHint"] = "Steam 中屏蔽 · 在 Steam 解除（好友 → 已屏蔽）",
                ["BLOCK.steamOnly"] = "在 Steam 中取消",
                ["BLOCK.whenUnknown"] = "0.24 之前",
                ["BLOCK.from.detail"] = "房间详情",
                ["BLOCK.from.chat"] = "聊天",
                ["BLOCK.from.kick"] = "请出房间",
                ["BLOCK.from.old"] = "隐藏的房主",
                ["BLOCK.from.recent"] = "最近一起玩过",
                ["BLOCK.from.lobby"] = "等候室",
                ["BLOCK.from.host"] = "房间设置",
                ["BLOCK.from.unknown"] = "Lounge",

                ["CHATSET.cornerHint"] = "仅限跑图 · 等候室中自动摆放",
            },
            ["jpn"] = new Dictionary<string, string>
            {
                ["MENU.tip"] = "プロフィール · フレンド追加 · ブロック",
                ["MENU.open"] = "メニュー",
                ["MENU.viewRoom"] = "ルームを見る",
                ["MENU.profile"] = "Steam プロフィール",
                ["MENU.addFriend"] = "フレンド追加",
                ["MENU.kick"] = "退出させる",
                ["MENU.kickBlock"] = "退出させてブロック",
                ["MENU.block"] = "ブロック",
                ["MENU.unblock"] = "ブロック解除",
                ["MENU.steamBlocked"] = "Steam でブロック中",
                ["MENU.copy"] = "名前をコピー",
                ["MENU.hostHint"] = "名前 → 退出させる · ブロック",

                ["BLOCK.what"] = "ルーム · チャット非表示 · 自分のルームに参加不可",
                ["BLOCK.refusedTitle"] = "参加不可",
                ["BLOCK.refused"] = "現在参加不可",
                ["BLOCK.hostNotice"] = "{name} 参加不可 · ブロック中",

                ["BLOCK.sortNewest"] = "並び：新しい順",
                ["BLOCK.sortName"] = "並び：名前順",
                ["BLOCK.steam"] = "Steam でブロック",
                ["BLOCK.steamHint"] = "Steam でブロック · 解除は Steam（フレンド → ブロック）",
                ["BLOCK.steamOnly"] = "Steam で解除",
                ["BLOCK.whenUnknown"] = "0.24 以前",
                ["BLOCK.from.detail"] = "ルーム詳細",
                ["BLOCK.from.chat"] = "チャット",
                ["BLOCK.from.kick"] = "退出させた",
                ["BLOCK.from.old"] = "非表示のホスト",
                ["BLOCK.from.recent"] = "最近一緒に遊んだ人",
                ["BLOCK.from.lobby"] = "待機室",
                ["BLOCK.from.host"] = "ホスト設定",
                ["BLOCK.from.unknown"] = "Lounge",

                ["CHATSET.cornerHint"] = "ラン中のみ · 待機室は自動配置",
            },
            // #94: the other game languages, one file each (Localization/Languages).
            ["zht"] = Zht.Block,
            ["deu"] = Deu.Block,
            ["esp"] = Esp.Block,
            ["spa"] = Spa.Block,
            ["fra"] = Fra.Block,
            ["ind"] = Ind.Block,
            ["ita"] = Ita.Block,
            ["pol"] = Pol.Block,
            ["ptb"] = Ptb.Block,
            ["rus"] = Rus.Block,
            ["tha"] = Tha.Block,
            ["tur"] = Tur.Block,
        };
}
