# Technikai hibanapló

Helye Windows alatt: `%LOCALAPPDATA%\SqlPlanVisualizer\Diagnostics`.
A napi `diagnostic-yyyy-MM-dd.jsonl` fájlok JSON-soronként tárolják a hibák UTC idejét, műveletét, kivételtípusát, HResult értékét, SQLSTATE kódját (ha van) és a hívási lánc metódusneveit.

SQL-szöveg, paraméterérték, jelszó, kapcsolatstring, kivételüzenet, Exception.Data és forrásfájlútvonal nem kerül a naplóba. A műveletnév kizárólag kódban rögzített technikai azonosító legyen. Emiatt a napló kevesebb üzleti részletet tartalmaz, viszont megmutatja a hiba típusát és keletkezési helyét.

A napló külön működik az elemzési előzményektől. Megszakításokat nem kezel hibaként. Az írás best-effort: jogosultsági vagy lemezhiba nem akadályozza az alkalmazást. Napi maximum 2 MB, 14 napnál régebbi saját napi fájlok törlése a következő naplóíráskor. A nem kezelt hibák naplózása nem nyeli el a hibát, nem állítja biztonságosan folytathatónak az alkalmazás állapotát.
