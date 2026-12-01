# Testplan 0.3.13 (Opus; maximaal vier stappen)

1. Installeer pas met gesloten game via de exacte regel in `artifacts/HASHES.txt`.
   Speel op Fields dezelfde pinned Ambush met zeven vijanden uit het aangeleverde
   log. Lees `Expedition spawn: pattern=Ambush stage=<1-5> placed=<k>/7`;
   bij open grond hoort 2-4 met 7/7 te verschijnen. Een retry moet dezelfde keuze
   en posities geven. `spawn adapter unavailable` is een fout om te onderzoeken.
2. Speel een groep met minstens twee flankers. Lees `flankLeft`, `flankRight`,
   `bearingL` en `bearingR` in dezelfde spawnregel: beide kanten bezet, gemiddelde
   absolute hoek 60-90 graden. Controleer in beeld de posities aan beide kanten.
   Lees ook `Expedition spawn verification:`; geen verwisselde naam/rolvolgorde.
3. Speel verschillende gewone rondes en Swarm/Line/Split/Ambush. Gewone rondes
   mogen Wedge/Line/EchelonLeft/EchelonRight/Column/Scattered/Pincer afwisselen;
   specials behouden hun patroon. Bij stage 5 noemt `Expedition spawn native slots:`
   uitsluitend achterblijvers; geslaagde groepen moeten zichtbaar blijven staan.
4. Controleer Fields en een kaart met water/hellingen: geen verplaatste tank in
   water, op steile grond, binnen 300 m van eigen tanks of binnen 24,5 m van een
   andere tank. Lees `Expedition spawn water:`, `formation APPLIED` en de bestaande
   `spawn settle`-diagnostiek (indien DetailedLogging aan staat). Noteer bij stage 5
   de native slots apart: hun grond/afstand is niet opnieuw gevalideerd.
