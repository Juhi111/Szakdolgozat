# Automatikus ellenőrzés GitHub Actions segítségével

A `.github/workflows/build-and-test.yml` push és pull request esetén elindítja a buildet és a teszteket. Minden ág ellenőrzött, amely tartalmazza ezt a fájlt. Kézi indítás a GitHub Actions → Build and test → Run workflow menüben érhető el, miután a workflow a főágra is bekerült.

| Ellenőrzés | Környezet | Tartalom |
|---|---|---|
| Linux - Core and Infrastructure | Ubuntu 24.04, .NET 8 SDK | SqlPlanVisualizer.Tests fordítása és tesztelése, a Core és Infrastructure függőségekkel |
| Windows - Desktop | Windows Server 2022, .NET 8 SDK | WPF alkalmazás és SqlPlanVisualizer.Desktop.Tests fordítása, Desktop-tesztek futtatása |

Mindkét job Release konfigurációt használ. A futtatókörnyezetben létrejövő global.json a .NET 8 SDK-t választja ki akkor is, ha a gépen újabb SDK is telepítve van; ez a fájl nem kerül a repóba. A projektfájlok jelenlegi célkeretrendszere .NET 8; a külön ConnectionTest konzolos próbaprojekt nem része ennek az ellenőrzésnek. A jobok egymástól függetlenek, egyik hibája nem szakítja meg a másikat. Ugyanarra az ágra érkező újabb push leállítja az előző, még futó ellenőrzést.

## Eredmény megtekintése

1. Push után nyisd meg a repó **Actions** fülét.
2. Válaszd a **Build and test** futást, és ellenőrizd a hozzá tartozó ágat és commitot.
3. Zöld jelzés: mindkét ellenőrzés sikerült. Piros: legalább az egyik lépés hibás; a jobon belül megnyitható a naplója.
4. Az **Artifacts** részből 14 napig letölthetők a TRX teszteredmények. Buildhiba esetén még nem feltétlenül keletkezik tesztjelentés.

A teszthibák megbuktatják a jobot. Egy elakadt tesztet két perc után megszakít a tesztfuttató; a teljes jobokra is van időkorlát. Az ellenőrzés nem nyomogatja végig az alkalmazás ablakait, ezért a kézi felületi próba továbbra is szükséges.

## Adatbázisos tesztek

A workflow nem kap valódi adatbázis-kapcsolatot vagy jelszót. A `SQLPLAN_METADATA_TEST_CONNECTION` változóhoz kötött élő PostgreSQL-tesztek ezért **kihagyottként** jelennek meg, nem sikeresként. A többi teszt lefut. Az élő tesztek külön, erre létrehozott tesztadatbázison futtathatók; CI-s PostgreSQL-szolgáltatás később külön hozzáadható.

A workflow csak olvasási jogosultságot kap a repóhoz; nem deployol, nem pushol, nem merge-el. A zöld ellenőrzés jelenleg tájékoztatás: a main ágba történő merge kötelező feltételévé a GitHub branch protection/ruleset beállításában tehető. Ezt a repóbeállítást ez a fejlesztés nem változtatja meg.
