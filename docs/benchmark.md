# Goatload release check

Filled in by hand on Chris's PC with the installed build (M5 plan, Task 5). File names and sizes only, no site names.

## Memory at idle

Goatload in the tray, window closed, 10 minutes idle, no downloads:

```powershell
(Get-Process Goatload,aria2c | Measure-Object WorkingSet64 -Sum).Sum / 1MB
```

Target: about 100 MB or less.

| Date | Build | MB |
|---|---|---|
| | 1.0.0 | |

## Speed: IDM vs Goatload

The same large file, same connection, three runs each, average MB/s. Goatload must not be slower.

| Date | File | Size | IDM MB/s (avg of 3) | Goatload MB/s (avg of 3) |
|---|---|---|---|---|
| | | | | |

## Video check

A video grabbed through Edge with the installed build, once public and once private (nothing written down about the site). Private: lands in the private folder, shows only under Private, no name in toasts, tray or Edge's download list.

| Date | Public | Private |
|---|---|---|
| | | |
