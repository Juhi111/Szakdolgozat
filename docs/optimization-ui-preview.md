# Gyors optimalizálás – felületi előnézet

Ezen az ágon az alkalmazás induláskor az OptimizationPreviewWindow ablakot nyitja meg.
A Gyors optimalizálás és az Eredmény – előnézet fülek a két képernyőt mutatják.
A forrásválasztó fülek és a lenyitható magyarázatok hagyományos WPF vezérlők.

A gombokon nincs Command vagy Click eseménykezelő. Nincs adatbázis-kapcsolat,
lekérdezés-futtatás, átírás, fájlbetöltés vagy mentés. A kapcsolati és mérési adatok
szemléltetők, a szerkesztett szöveg csak az ablak élettartamáig marad meg.

A korábbi MainWindow és a meglévő munkafolyamat változatlanul megmaradt.
Visszaállításához az App.xaml StartupUri értéke MainWindow.xaml legyen.
A felületterv színei és stílusai az előnézeti ablakra korlátozódnak.

Mindkét képernyő egyetlen külső görgethető tartalmat használ. A SQL-szerkesztő
külön görgetése csak a hosszú SQL-szövegre vonatkozik; a kártyák és a részletek
nem tartalmaznak további görgethető listákat.
