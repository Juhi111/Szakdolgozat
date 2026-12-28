# Olvashatóság és tagolás

- Az egyszerű auto-property maradjon egy sorban: `public bool HasGroupBy { get; init; }`.
- Egy logikai művelet legyen egy sor; hosszú értékadás- és értesítéssorokat bontsunk külön utasításokra.
- Rövid guard maradhat egy sorban. Összetett feltételt logikai csoportonként tördeljünk; az önálló jelentéssel bíró feltétel kaphat elnevezett segédmetódust.
- A rövid hívásokhoz ne legyen argumentumonként új sor. Hosszú hívásnál az összetartozó argumentumok kerüljenek együtt.
- XAML-ben az elemek hierarchiája legyen követhető; összetett elemek és szomszédos vezérlők külön sorokon álljanak.
- Üres sor felelősségváltáskor kell, nem minden értékadás között.
- A komment a miértet, korlátot vagy veszélyes kivételt magyarázza. Ne ismételje a metódus nevét.
- A típus-, NULL-, jogosultság-, verzió- és mentési ellenőrzés nem fölösleges kód. Refaktoráláskor maradjon meg, a hozzá tartozó regressziós teszttel együtt.

A `.editorconfig` és a `dotnet format whitespace SqlPlanVisualizer/SqlPlanVisualizer.sln` az alapformázást segíti; a logikai tagolás továbbra is review-feladat. A tisztán formázó változtatás külön commit legyen.
