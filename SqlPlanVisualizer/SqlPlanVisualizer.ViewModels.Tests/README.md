# Platformfüggetlen felületi tesztek

Ez a projekt a tényleges felületi ViewModel-forrásokat és tesztjeiket fordítja `net8.0` tesztkönyvtárba. Csak a natív fájlválasztót helyettesíti tesztváltozattal; az állapotváltások, megszakítások, pillanatképek, állapotjelzések és parancsok Linuxon és Windowson is ugyanazt a kódot használják.

```sh
dotnet test SqlPlanVisualizer/SqlPlanVisualizer.ViewModels.Tests/SqlPlanVisualizer.ViewModels.Tests.csproj -c Release
```

A `SqlPlanVisualizer.Desktop.Tests` továbbra is a Windows WPF-tesztcsomag. Ez a projekt a tényleges nézetek, kötések és navigáció Windows alatti ellenőrzését egészíti ki.
