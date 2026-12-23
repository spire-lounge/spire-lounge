# Language and country names

`names.tsv` holds the names of the game's 16 languages and of every country with a flag, in each of those languages. It is
embedded in `SpireLounge.dll`. Don't edit it by hand: change `tools/localenames/Program.cs` and make it again.

From [Unicode CLDR](https://github.com/unicode-org/cldr-json) 49.0.0, npm package `cldr-localenames-full` (Unicode License
v3, `LICENSE-unicode.txt`): a choice of names, with a list row's first letter in capitals. Unpack the package into
`.tmp/cldr` and run, from the repository root:

```sh
dotnet run --project tools/localenames -- .tmp/cldr/main art/flags/flags.txt art/names/names.tsv 49.0.0
```
