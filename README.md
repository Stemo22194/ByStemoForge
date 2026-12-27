# ByStemo Forge

Libreria di modelli e moduli da adattare ai progetti. Secondo programma della suite By Stemo, dopo Scope.

Forge cataloga, compila e copia file: per lui un modello è una cartella, qualunque linguaggio contenga.

## Uso

Forge si apre sulla **Home**, con i progetti recenti da aprire con un clic e quello ancora in preparazione.

1. **Modelli:** scegli una base, o un modulo, dalla libreria.
2. **Progetto:** trascina i moduli sulla pagina, compila i dati del cliente, crea il progetto.
   Logo e foto si scelgono dal computer o si trascinano nel pannello dei dati. Forge ne usa una copia alleggerita e senza la posizione GPS: gli originali non cambiano.
   Con **Codice** (Ctrl+E) modifichi il sorgente dei blocchi vedendo il risultato. La modifica vale solo per il progetto, finché non scegli **Salva nel modello**.
   Con **Da Scope** parti da una consulenza: Forge riprende i dati del cliente, propone i modelli collegati ai servizi richiesti e mette il resto tra le cose da fare.
   Con **Apri progetto** (Ctrl+O) riprendi un progetto già creato e aggiungi altri moduli, senza toccare ciò che hai modificato a mano.
   Con **Esporta** ottieni il sito pronto da pubblicare, la pagina in un unico file, un solo blocco, un'immagine o l'elenco delle cose da fare.
3. **Nuovo modello:** trasforma un lavoro finito in un modello, e l'originale viene solo letto. Oppure **Crea un modello** da zero: Forge prepara una struttura che funziona già e la apre nell'editor.

L'editor dei modelli tiene insieme file, codice, anteprima e parti variabili. Lo stesso si apre con **Modifica il codice** su un modello della libreria.

Al primo avvio la libreria viene creata in `Documenti\ByStemo Forge\Modelli`, con una base e quattro moduli di esempio. La libreria vera è quella che costruisci tu, dai tuoi lavori. La cartella si cambia dalle impostazioni. **Esporta modelli** e **Importa modelli** la mettono al sicuro o la portano su un altro computer.

Per iniziare c'è la [guida breve](docs/guida.md).

Le regole per scrivere un modello sono in [docs/formato-e-schermate.md](docs/formato-e-schermate.md).

Cosa arriva dopo è nella [tabella di marcia](docs/tabella-di-marcia.md).

## Struttura

| Cartella | Contenuto |
|---|---|
| `src/ByStemo.Forge.Core` | Il motore: schede, segnaposto, innesti, creazione, estrazione, modifica dei modelli, progetti riaperti, esportazione, archivi di modelli, archivio di Scope |
| `src/ByStemo.Forge.UI` | L'applicazione WPF, .NET 8 |
| `modelli` | I primi modelli, inclusi nell'eseguibile |
| `tests` | Test del motore |
| `installer` | Script di Inno Setup |
| `docs` | Guida, formato dei modelli e prototipi |

## Compilare

```powershell
dotnet test tests/ByStemo.Forge.Tests
powershell -ExecutionPolicy Bypass -File installer/build-installer.ps1
```

L'anteprima usa Microsoft Edge WebView2, già presente in Windows 11.

Impostazioni, bozza e registro degli errori stanno in `%APPDATA%\ByStemo\Forge`. La variabile `BYSTEMO_FORGE_DATA` sposta tutto in un'altra cartella, per le prove. `BYSTEMO_SCOPE_DATA` fa lo stesso per l'archivio di Scope.

Prima di aggiornare un progetto, Forge conserva i file che cambia in `%APPDATA%\ByStemo\Forge\copie`.

## Aggiornamenti

All'apertura Forge chiede a GitHub se c'è una versione più recente e, se c'è, la propone in una barra in alto. Non invia dati sui clienti o sul lavoro. Senza internet non mostra nulla.

L'avviso compare quando su GitHub c'è una release con:

- un tag più alto della versione installata, per esempio `v1.1`, uguale a `<Version>` nel progetto UI e a `MyAppVersion` nello script dell'installer;
- l'installer `ByStemo.Forge-Setup-….exe` allegato;
- "pre-release" non selezionato, dalla 1.0 in poi. Prima della 1.0 valgono anche le pre-release.

## Licenza

Copyright 2026 By Stemo. Il codice è distribuito con licenza [Apache 2.0](LICENSE): si può usare, modificare e vendere, conservando licenza e crediti. Nome, logo e motto By Stemo sono esclusi: le regole sono in [MARCHIO.md](MARCHIO.md). Componenti di altri autori e relative licenze sono in [NOTICE](NOTICE) e nella cartella [licenze](licenze).

**I siti creati con Forge sono di chi li crea.** Anche partendo dai modelli di esempio si possono modificare, vendere e consegnare al cliente senza allegare la licenza e senza citare By Stemo.
