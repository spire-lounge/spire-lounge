using System.Collections.Generic;

namespace SpireLounge.Localization;

/// <summary>
/// Text for "My Mods" (the mod checklist), restarts and save protection (M3, #13). Kept apart from
/// <see cref="Strings"/> so parallel work doesn't collide in one file; <see cref="LoungeText"/> reads both.
/// Same rules: English is complete, "{name}" placeholders, no braces in "title"/"description".
/// </summary>
internal static class ModStrings
{
    public static readonly IReadOnlyDictionary<string, string> Eng = new Dictionary<string, string>
    {
        // Passes our own already-formatted text to game widgets that take a localization key.
        ["TEXT"] = "{text}",

        ["MODS.button"] = "My Mods",
        ["MODS.title"] = "My Mods",
        ["MODS.subtitle"] = "Ticked = on · changes need a restart",
        ["MODS.empty"] = "No mods",
        ["MODS.source.folder"] = "Mods folder",
        ["MODS.source.workshop"] = "Workshop",
        ["MODS.gameplay"] = "Gameplay",
        ["MODS.other"] = "Convenience",
        ["MODS.status.on"] = "On",
        ["MODS.status.off"] = "Off",
        ["MODS.status.turnsOn"] = "On after restart",
        ["MODS.status.turnsOff"] = "Off after restart",
        ["MODS.also.workshop"] = "Also in Workshop", // #170
        ["MODS.also.folder"] = "Also in mods folder",
        ["MODS.status.failed"] = "Couldn't load",
        ["MODS.status.locked"] = "Lounge needs it",
        ["MODS.apply"] = "Apply and Quit",
        ["MODS.undo"] = "Undo",
        ["MODS.noChanges"] = "No changes",
        ["MODS.pending"] = "Changes: {count} · after restart",

        ["MODS.confirm.title"] = "Quit the game to apply?",
        ["MODS.confirm.on"] = "Turn on: {list}",
        ["MODS.confirm.off"] = "Turn off: {list}",
        ["MODS.confirm.gameplay"] = "Gameplay mods change · joinable rooms change",
        ["MODS.confirm.footer"] = "Saves backed up first",
        ["MODS.confirm.again"] = "Start again from Steam",
        ["MODS.confirm.yes"] = "Quit",
        ["MODS.confirm.no"] = "Cancel",

        ["RESTART.failed.title"] = "Closing the game failed",
        ["RESTART.failed"] = "Choices saved · quit and start the game",
        ["MODS.writeFailed"] = "Mod settings change failed · nothing changed",

        ["SAVE.restore.title"] = "Restore modded progress?",
        ["SAVE.restore.body"] = "Modded saves missing (Steam Cloud) · backup: {time}\n\nRestore + quit?\nStart again from Steam",
        ["SAVE.restore.yes"] = "Restore and Quit",
        ["SAVE.restore.no"] = "Don't Restore",
        ["SAVE.restore.failed"] = "Restore failed · copies: mod_configs/SpireLounge/backups",
    };

    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ByLanguage =
        new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["kor"] = new Dictionary<string, string>
            {
                ["MODS.button"] = "내 모드",
                ["MODS.title"] = "내 모드",
                ["MODS.subtitle"] = "체크 = 켜짐 · 바꾸면 재시작",
                ["MODS.empty"] = "모드 없음",
                ["MODS.source.folder"] = "mods 폴더",
                ["MODS.source.workshop"] = "창작마당",
                ["MODS.gameplay"] = "게임플레이",
                ["MODS.other"] = "편의",
                ["MODS.status.on"] = "켜짐",
                ["MODS.status.off"] = "꺼짐",
                ["MODS.status.turnsOn"] = "재시작하면 켜짐",
                ["MODS.status.turnsOff"] = "재시작하면 꺼짐",
                ["MODS.also.workshop"] = "창작마당에도 있음", // #170
                ["MODS.also.folder"] = "mods 폴더에도 있음",
                ["MODS.status.failed"] = "불러오지 못함",
                ["MODS.status.locked"] = "라운지에 필요",
                ["MODS.apply"] = "적용하고 끄기",
                ["MODS.undo"] = "되돌리기",
                ["MODS.noChanges"] = "바뀐 것 없음",
                ["MODS.pending"] = "바꿈 {count}개 · 재시작 후 적용",

                ["MODS.confirm.title"] = "게임을 끄고 적용?",
                ["MODS.confirm.on"] = "켜기: {list}",
                ["MODS.confirm.off"] = "끄기: {list}",
                ["MODS.confirm.gameplay"] = "게임플레이 모드 바뀜 · 들어갈 수 있는 방도 바뀜",
                ["MODS.confirm.footer"] = "세이브 먼저 백업",
                ["MODS.confirm.again"] = "Steam에서 다시 켜기",
                ["MODS.confirm.yes"] = "게임 끄기",
                ["MODS.confirm.no"] = "취소",

                ["RESTART.failed.title"] = "게임 끄기 실패",
                ["RESTART.failed"] = "선택 저장됨 · 게임을 껐다 켜기",
                ["MODS.writeFailed"] = "모드 설정 변경 실패 · 바뀐 것 없음",

                ["SAVE.restore.title"] = "모드 진행도 복원?",
                ["SAVE.restore.body"] = "모드 세이브 없음 (Steam 클라우드) · 백업: {time}\n\n복원하고 게임 끄기?\nSteam에서 다시 켜기",
                ["SAVE.restore.yes"] = "되살리고 끄기",
                ["SAVE.restore.no"] = "되살리지 않음",
                ["SAVE.restore.failed"] = "복원 실패 · 사본: mod_configs/SpireLounge/backups",
            },
            ["zhs"] = new Dictionary<string, string>
            {
                ["MODS.button"] = "我的模组",
                ["MODS.title"] = "我的模组",
                ["MODS.subtitle"] = "勾选 = 启用 · 更改需重启",
                ["MODS.empty"] = "没有模组",
                ["MODS.source.folder"] = "mods 文件夹",
                ["MODS.source.workshop"] = "创意工坊",
                ["MODS.gameplay"] = "玩法",
                ["MODS.other"] = "便利",
                ["MODS.status.on"] = "已启用",
                ["MODS.status.off"] = "已停用",
                ["MODS.status.turnsOn"] = "重启后启用",
                ["MODS.status.turnsOff"] = "重启后停用",
                ["MODS.also.workshop"] = "创意工坊也有", // #170
                ["MODS.also.folder"] = "mods 文件夹也有",
                ["MODS.status.failed"] = "加载失败",
                ["MODS.status.locked"] = "大厅必需",
                ["MODS.apply"] = "应用并退出",
                ["MODS.undo"] = "撤销",
                ["MODS.noChanges"] = "没有更改",
                ["MODS.pending"] = "更改 {count} 项 · 重启后生效",

                ["MODS.confirm.title"] = "退出游戏以应用？",
                ["MODS.confirm.on"] = "启用：{list}",
                ["MODS.confirm.off"] = "停用：{list}",
                ["MODS.confirm.gameplay"] = "游戏性模组变化 · 可加入的房间也会变",
                ["MODS.confirm.footer"] = "先备份存档",
                ["MODS.confirm.again"] = "从 Steam 重新打开",
                ["MODS.confirm.yes"] = "退出",
                ["MODS.confirm.no"] = "取消",

                ["RESTART.failed.title"] = "关闭游戏失败",
                ["RESTART.failed"] = "选择已保存 · 需手动重启游戏",
                ["MODS.writeFailed"] = "模组设置更改失败 · 未更改",

                ["SAVE.restore.title"] = "恢复模组进度？",
                ["SAVE.restore.body"] = "模组存档丢失（Steam 云）· 备份：{time}\n\n恢复并退出游戏？\n从 Steam 重新打开",
                ["SAVE.restore.yes"] = "恢复并退出",
                ["SAVE.restore.no"] = "不恢复",
                ["SAVE.restore.failed"] = "恢复失败 · 副本：mod_configs/SpireLounge/backups",
            },
            ["jpn"] = new Dictionary<string, string>
            {
                ["MODS.button"] = "自分の MOD",
                ["MODS.title"] = "自分の MOD",
                ["MODS.subtitle"] = "チェック = オン · 変更は再起動後",
                ["MODS.empty"] = "MOD なし",
                ["MODS.source.folder"] = "mods フォルダ",
                ["MODS.source.workshop"] = "ワークショップ",
                ["MODS.gameplay"] = "ゲームプレイ",
                ["MODS.other"] = "便利",
                ["MODS.status.on"] = "有効",
                ["MODS.status.off"] = "無効",
                ["MODS.status.turnsOn"] = "再起動後に有効",
                ["MODS.status.turnsOff"] = "再起動後に無効",
                ["MODS.also.workshop"] = "ワークショップにもあり", // #170
                ["MODS.also.folder"] = "mods フォルダにもあり",
                ["MODS.status.failed"] = "読み込み失敗",
                ["MODS.status.locked"] = "ラウンジに必要",
                ["MODS.apply"] = "適用して終了",
                ["MODS.undo"] = "元に戻す",
                ["MODS.noChanges"] = "変更なし",
                ["MODS.pending"] = "変更 {count}件 · 再起動後に反映",

                ["MODS.confirm.title"] = "ゲームを終了して適用？",
                ["MODS.confirm.on"] = "有効化: {list}",
                ["MODS.confirm.off"] = "無効化: {list}",
                ["MODS.confirm.gameplay"] = "ゲームプレイ MOD 変更 · 参加できるルームも変化",
                ["MODS.confirm.footer"] = "先にセーブをバックアップ",
                ["MODS.confirm.again"] = "Steam から起動し直し",
                ["MODS.confirm.yes"] = "終了",
                ["MODS.confirm.no"] = "キャンセル",

                ["RESTART.failed.title"] = "ゲーム終了失敗",
                ["RESTART.failed"] = "選択は保存済み · 手動で再起動",
                ["MODS.writeFailed"] = "MOD 設定の変更失敗 · 変更なし",

                ["SAVE.restore.title"] = "MOD 用の進行を復元？",
                ["SAVE.restore.body"] = "MOD 用セーブなし（Steam クラウド）· バックアップ: {time}\n\n復元してゲーム終了？\nSteam から起動し直し",
                ["SAVE.restore.yes"] = "復元して終了",
                ["SAVE.restore.no"] = "復元しない",
                ["SAVE.restore.failed"] = "復元失敗 · コピー: mod_configs/SpireLounge/backups",
            },
            // #94: the other game languages, one file each (Localization/Languages).
            ["zht"] = Zht.Mods,
            ["deu"] = Deu.Mods,
            ["esp"] = Esp.Mods,
            ["spa"] = Spa.Mods,
            ["fra"] = Fra.Mods,
            ["ind"] = Ind.Mods,
            ["ita"] = Ita.Mods,
            ["pol"] = Pol.Mods,
            ["ptb"] = Ptb.Mods,
            ["rus"] = Rus.Mods,
            ["tha"] = Tha.Mods,
            ["tur"] = Tur.Mods,
        };
}
