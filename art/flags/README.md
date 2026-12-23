# Country flags

`flags.png` is one picture with 250 flags, 32×24 each with a clear pixel around it, 16 in a row. `flags.txt` is its index:
the cell size, then the ISO 3166-1 codes in the order of the cells. Both are embedded in `SpireLounge.dll`.

From [flag-icons](https://github.com/lipis/flag-icons) 7.8.0 (MIT, `LICENSE-flag-icons.txt`), resized and reduced to 256
colours. To make them again, unpack that release into `.tmp/flags` and run, from the repository root:

```sh
dotnet run --project tools/flagatlas -- .tmp/flags/flags/4x3 .tmp/flags.png art/flags/flags.txt
python art/flags/pack.py .tmp/flags.png art/flags/flags.png   # needs Pillow
```
