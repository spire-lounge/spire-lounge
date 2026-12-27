using System.Collections.Generic;

namespace SpireLounge.Localization;

/// <summary>
/// Text for waiting for a room (#199), every game language in one file (like <see cref="FilterStrings"/>). Same rules
/// (#90): buttons are verbs, the marker says the state. The number of rooms on the marker is the list's own LIST.count.
/// Translations other than Korean are machine-made and need a native speaker's review (as #94's).
/// </summary>
internal static class WaitStrings
{
    public static readonly IReadOnlyDictionary<string, string> Eng = new Dictionary<string, string>
    {
        ["WAIT.start"] = "Wait for a Room",
        ["WAIT.stop"] = "Stop Waiting",
        ["WAIT.on"] = "Waiting for a room",
        ["WAIT.people"] = "Waiting: {count}",
        ["WAIT.more"] = "{count} more waiting",
        ["WAIT.section"] = "Waiting for a Room",
        ["WAIT.sound"] = "Sound when a room opens",
    };

    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ByLanguage =
        new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["kor"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "기다리기",
                ["WAIT.stop"] = "그만 기다리기",
                ["WAIT.on"] = "방 기다리는 중",
                ["WAIT.people"] = "기다리는 사람 {count}명",
                ["WAIT.more"] = "{count}명 더 기다리는 중",
                ["WAIT.section"] = "방 기다리기",
                ["WAIT.sound"] = "방이 열리면 소리",
            },
            ["zhs"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "等待房间",
                ["WAIT.stop"] = "停止等待",
                ["WAIT.on"] = "正在等待房间",
                ["WAIT.people"] = "等待中：{count} 人",
                ["WAIT.more"] = "还有 {count} 人在等待",
                ["WAIT.section"] = "等待房间",
                ["WAIT.sound"] = "有房间时提示音",
            },
            ["jpn"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "ルームを待つ",
                ["WAIT.stop"] = "待つのをやめる",
                ["WAIT.on"] = "ルーム待ち中",
                ["WAIT.people"] = "待機中 {count}人",
                ["WAIT.more"] = "ほかに{count}人が待機中",
                ["WAIT.section"] = "ルーム待ち",
                ["WAIT.sound"] = "ルームができたら音で通知",
            },
            ["deu"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "Auf Raum warten",
                ["WAIT.stop"] = "Nicht mehr warten",
                ["WAIT.on"] = "Warten auf Raum",
                ["WAIT.people"] = "Wartende: {count}",
                ["WAIT.more"] = "Weitere Wartende: {count}",
                ["WAIT.section"] = "Auf einen Raum warten",
                ["WAIT.sound"] = "Ton bei neuem Raum",
            },
            ["esp"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "Esperar sala",
                ["WAIT.stop"] = "Dejar de esperar",
                ["WAIT.on"] = "Esperando sala",
                ["WAIT.people"] = "Esperando: {count}",
                ["WAIT.more"] = "También esperando: {count}",
                ["WAIT.section"] = "Espera de sala",
                ["WAIT.sound"] = "Sonido al abrirse una sala",
            },
            ["spa"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "Esperar sala",
                ["WAIT.stop"] = "Dejar de esperar",
                ["WAIT.on"] = "Esperando sala",
                ["WAIT.people"] = "Esperando: {count}",
                ["WAIT.more"] = "También esperando: {count}",
                ["WAIT.section"] = "Espera de sala",
                ["WAIT.sound"] = "Sonido al abrirse una sala",
            },
            ["fra"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "Attendre une partie",
                ["WAIT.stop"] = "Ne plus attendre",
                ["WAIT.on"] = "En attente d'une partie",
                ["WAIT.people"] = "En attente : {count}",
                ["WAIT.more"] = "Aussi en attente : {count}",
                ["WAIT.section"] = "Attente d'une partie",
                ["WAIT.sound"] = "Son à l'ouverture d'une partie",
            },
            ["ind"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "Tunggu Lobi",
                ["WAIT.stop"] = "Berhenti Menunggu",
                ["WAIT.on"] = "Menunggu lobi",
                ["WAIT.people"] = "Menunggu: {count}",
                ["WAIT.more"] = "{count} orang lain menunggu",
                ["WAIT.section"] = "Menunggu Lobi",
                ["WAIT.sound"] = "Suara saat lobi dibuka",
            },
            ["ita"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "Attendi una stanza",
                ["WAIT.stop"] = "Non attendere più",
                ["WAIT.on"] = "In attesa di una stanza",
                ["WAIT.people"] = "In attesa: {count}",
                ["WAIT.more"] = "Altri in attesa: {count}",
                ["WAIT.section"] = "Attesa di una stanza",
                ["WAIT.sound"] = "Suono quando si apre una stanza",
            },
            ["pol"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "Czekaj na pokój",
                ["WAIT.stop"] = "Przestań czekać",
                ["WAIT.on"] = "Czekanie na pokój",
                ["WAIT.people"] = "Oczekujący: {count}",
                ["WAIT.more"] = "Inni oczekujący: {count}",
                ["WAIT.section"] = "Czekanie na pokój",
                ["WAIT.sound"] = "Dźwięk przy nowym pokoju",
            },
            ["ptb"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "Esperar Sala",
                ["WAIT.stop"] = "Parar de Esperar",
                ["WAIT.on"] = "Esperando sala",
                ["WAIT.people"] = "Esperando: {count}",
                ["WAIT.more"] = "Também esperando: {count}",
                ["WAIT.section"] = "Espera por Sala",
                ["WAIT.sound"] = "Som quando uma sala abrir",
            },
            ["rus"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "Ждать комнату",
                ["WAIT.stop"] = "Не ждать",
                ["WAIT.on"] = "Ожидание комнаты",
                ["WAIT.people"] = "Ожидают: {count}",
                ["WAIT.more"] = "Ещё ожидают: {count}",
                ["WAIT.section"] = "Ожидание комнаты",
                ["WAIT.sound"] = "Звук при появлении комнаты",
            },
            ["tha"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "รอห้อง",
                ["WAIT.stop"] = "เลิกรอ",
                ["WAIT.on"] = "กำลังรอห้อง",
                ["WAIT.people"] = "กำลังรอ: {count} คน",
                ["WAIT.more"] = "รออยู่อีก {count} คน",
                ["WAIT.section"] = "การรอห้อง",
                ["WAIT.sound"] = "เสียงเมื่อมีห้องเปิด",
            },
            ["tur"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "Oda Bekle",
                ["WAIT.stop"] = "Beklemeyi Bırak",
                ["WAIT.on"] = "Oda bekleniyor",
                ["WAIT.people"] = "Bekleyen: {count}",
                ["WAIT.more"] = "{count} kişi daha bekliyor",
                ["WAIT.section"] = "Oda Bekleme",
                ["WAIT.sound"] = "Oda açılınca ses",
            },
            ["zht"] = new Dictionary<string, string>
            {
                ["WAIT.start"] = "等待房間",
                ["WAIT.stop"] = "停止等待",
                ["WAIT.on"] = "正在等待房間",
                ["WAIT.people"] = "等待中：{count} 人",
                ["WAIT.more"] = "還有 {count} 人在等待",
                ["WAIT.section"] = "等待房間",
                ["WAIT.sound"] = "有房間時播放音效",
            },
        };
}
