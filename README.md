# Spire Lounge

A mod for Slay the Spire 2 that adds a public room list to multiplayer: open a room, find one, join it.

**To play, subscribe on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3856956697).**
This repository has the source code.

- Room list with search, filters and pages, quick join, six-character room codes
- Matches your gameplay mods to a room's before you join
- Room, host and lounge chat, a block list, recent players
- Host options: character rules, seats, ascension limits
- Steam lobbies only, no other server. 16 languages

## Build

You need Windows, the game installed through Steam, and the
[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0). A newer SDK works too, with the .NET 9 runtime for the tests.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

1. Makes an *API shell* from your own game install, in `.refs\`: the game's assemblies with all code, text and data
   removed. The compiler needs only the names in them. They still come from the game, so don't commit or share them.
2. Builds the mod into `dist\SpireLounge\`.
3. Runs the unit tests.

If the game is not found, add `-GameDir "<folder of SlayTheSpire2.exe>"`. The packages the build downloads and the files
it makes stay in this folder.

To try your build, copy `dist\SpireLounge` and the two license texts named in [NOTICE.md](NOTICE.md) into the game's
`mods` folder. If you are subscribed on the Workshop too, the game loads the copy with the higher version.

## About the code

- `src/SpireLounge.Core` has the logic with no game or Godot types, and the tests cover it. `src/SpireLounge` is the
  part inside the game.
- Each released version is one commit. Merged pull requests stand between them and are part of the next version.
- The daily work happens in a private repository, so comments mention things that are not here: test runs (`test-045`), a
  design doc, an autotest kit. A number like `#123` in a comment is an issue there, not one of this repository.
- The code was written with a lot of help from AI.

## License

The code is under the [MIT License](LICENSE). The name and the art are not: see [NOTICE.md](NOTICE.md), which also lists
the parts made by others. This is a fan-made mod, not affiliated with Mega Crit.

## Issues and pull requests

Bug reports, ideas and pull requests are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md). Questions about playing can also go
to the comments on the Workshop page.

---

## 한국어

Slay the Spire 2 멀티플레이에 공개 방 목록을 더하는 모드입니다. 플레이하려면
[창작마당](https://steamcommunity.com/sharedfiles/filedetails/?id=3856956697)에서 구독하세요. 이 저장소에는 소스 코드가 있습니다.

- 빌드: Windows에 게임(Steam)과 .NET 9 SDK를 설치하고 위의 명령을 실행합니다. 결과는 `dist\SpireLounge\`에 생깁니다.
- 라이선스: 코드는 MIT입니다. 이름과 그림은 MIT가 아닙니다. 고쳐서 배포할 때는 다른 이름과 다른 그림을 쓰세요([NOTICE.md](NOTICE.md)).
- 코드는 AI의 도움을 많이 받아 만들었습니다.
- 버그 신고 · 제안(이슈)과 PR을 받습니다([CONTRIBUTING.md](CONTRIBUTING.md)). 플레이 문의는 창작마당 댓글로도 됩니다.
