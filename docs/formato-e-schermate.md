# Forge: formato dei modelli e schermate

"Forge" è un nome provvisorio. L'interfaccia scelta è la [variante B, studio](prototipo-b-studio.html). La [variante A, banco](prototipo-a-banco.html) resta come riferimento.

## Che cos'è

Una libreria di modelli già pronti, da adattare al progetto. Forge cataloga, compila e copia file. Non conosce i linguaggi: per lui un modello è una cartella.

Ci sono due tipi di modello:

- **Base:** un progetto completo da cui partire.
- **Modulo:** un pezzo da aggiungere a una base, come listino, galleria o form contatto.

## Il formato

### Una cartella per modello

```
Libreria/
  vetrina-locale/
    modello.json      la scheda
    anteprima.png     l'immagine nel catalogo
    file/             tutto quello che viene copiato
      index.html
      assets/...
```

La libreria è una cartella normale: si può aprire, copiare e tenere sotto Git. Non c'è un database da mantenere allineato.

### La scheda di una base

```json
{
  "formato": 1,
  "id": "vetrina-locale",
  "tipo": "base",
  "nome": "Vetrina per locali",
  "descrizione": "Una pagina per ristoranti, bar e botteghe.",
  "versione": 1,
  "verificato": "2026-12-25",
  "tecnologia": "html",
  "scope": ["Sito vetrina"],
  "campi": [
    { "chiave": "NOME_CLIENTE", "etichetta": "Nome del locale", "tipo": "testo", "esempio": "Trattoria Esempio", "obbligatorio": true },
    { "chiave": "TELEFONO", "etichetta": "Telefono", "tipo": "telefono", "esempio": "+39 02 0000000" },
    { "chiave": "COLORE_PRINCIPALE", "etichetta": "Colore principale", "tipo": "colore", "esempio": "#A81D1D" }
  ],
  "passaggi": ["Sostituisci le foto in assets/img."]
}
```

### La scheda di un modulo

```json
{
  "formato": 1,
  "id": "form-contatto",
  "tipo": "modulo",
  "nome": "Form contatto",
  "versione": 1,
  "verificato": "2026-12-25",
  "tecnologia": "html",
  "scope": ["Form contatto"],
  "innesti": { "stile": "stile.html", "sezioni": "sezione.html", "script": "script.html" },
  "campi": [
    { "chiave": "EMAIL", "etichetta": "Email", "tipo": "email", "esempio": "info@example.com", "obbligatorio": true }
  ],
  "passaggi": ["Collega il form al servizio che riceve i messaggi."]
}
```

- **`tecnologia`** decide la compatibilità: un modulo si propone solo con basi della stessa tecnologia.
- **`scope`** elenca servizi e funzionalità di Scope a cui il modello corrisponde, con gli stessi nomi. Serve per i suggerimenti e si sceglie da un elenco, in "Nuovo modello" o in "Modelli".
- **`passaggi`** è ciò che resta da fare a mano, mostrato alla fine.
- **`innesti`** indica i frammenti da inserire nella base; i loro file stanno accanto a `modello.json`. Se il modulo ha anche una cartella `file/`, viene copiata nel progetto.

### Le parti variabili

Nei file una parte variabile si scrive `__NOME_CLIENTE__`. Ho scartato `{{nome_cliente}}` perché quelle parentesi sono già usate da React, Vue e molti altri strumenti.

| Scrittura | Risultato con "+39 02 1234567" o "Bar Rosa & Figli" |
|---|---|
| `__TELEFONO__` | +39 02 1234567 |
| `__TELEFONO:tel__` | +39021234567, per i link di chiamata. Senza prefisso internazionale il numero è considerato italiano |
| `__TELEFONO:cifre__` | 39021234567, per i link di WhatsApp |
| `__NOME_CLIENTE:slug__` | bar-rosa-figli, per cartelle e indirizzi |
| `__NOME_CLIENTE:url__` | Bar%20Rosa%20%26%20Figli, per i parametri dei link |
| `__NOME_CLIENTE:js__` | testo sicuro dentro uno script |

Regole:

- Si sostituiscono solo le chiavi dichiarate nella scheda. Tutto il resto rimane com'è.
- I valori vengono adattati al file: `&` diventa `&amp;` in HTML, le virgolette sono protette in JSON.
- Dentro un blocco `<script>` di una pagina HTML, compresi i dati strutturati per Google, vale la protezione di JavaScript e non quella di HTML.
- I segnaposto valgono anche nei nomi di file e cartelle: si scrive `__NOME_CLIENTE__` e il valore prende da solo la forma semplificata, perché Windows non ammette i due punti nei nomi.
- Immagini, font e altri file non di testo vengono copiati identici.
- Base e moduli che usano la stessa chiave condividono il valore: il telefono si scrive una volta.

Tipi di campo: `testo`, `testo-lungo`, `email`, `telefono`, `url`, `colore`, `scelta`, `immagine`, `immagini`.

### Logo e foto

```json
{ "chiave": "LOGO", "etichetta": "Logo", "tipo": "immagine", "esempio": "assets/logo.svg" }
```

- `esempio` è un file dentro `file/`: resta al suo posto finché non si sceglie un'immagine, poi sparisce. Per `immagini` se ne indicano più di uno, separati da virgole. Può anche mancare.
- `__LOGO__` diventa l'indirizzo dell'immagine visto dal file in cui è scritto, `__LOGO:descrizione__` il testo alternativo.
- Ciò che sta tra questi commenti si ripete per ogni immagine, e sparisce se non ce n'è nessuna:

```html
<!-- forge:ripeti FOTO -->
<img src="__FOTO__" alt="__FOTO:descrizione__">
<!-- forge:fine FOTO -->
```

- Un'immagine non scelta diventa una voce di `DA-FARE.md`.
- Le foto JPG sono riportate a 2000 pixel al massimo, raddrizzate e senza i dati della fotocamera. I PNG si riducono solo se più grandi. SVG, WebP, GIF e AVIF restano identici.

### I punti di innesto

Una base dichiara dove accetta i moduli con un commento:

```html
<!-- forge:stile -->
<!-- forge:sezioni -->
<!-- forge:script -->
```

Negli altri linguaggi si usa il loro commento: `// forge:rotte`, `# forge:rotte`, `/* forge:rotte */`.

Forge inserisce i frammenti sopra al commento, nell'ordine scelto, e lascia il commento al suo posto per le aggiunte future. È solo testo, quindi vale per qualsiasi linguaggio. Se il punto manca, Forge non indovina: mette il frammento nella cartella `da-inserire` del progetto e aggiunge l'inserimento ai passaggi manuali.

### Colori e font condivisi

Perché un modulo prenda l'aspetto della base, tutti i modelli `html` usano gli stessi nomi:

```css
--colore-principale  --colore-sfondo  --colore-testo  --colore-tenue
--font-titoli        --font-testo
```

Le classi di un modulo iniziano con il suo id, per esempio `.form-contatto__campo`, così due moduli non si disturbano. Ogni modulo definisce da sé i propri margini, per stare bene anche in basi diverse.

### Il ricordo nel progetto

Nel progetto creato resta un file `forge.json` con base, moduli, versioni e valori usati. Serve per aggiungere un modulo mesi dopo senza riscrivere i dati. Se restano cose da fare a mano, l'elenco è in `DA-FARE.md`. Non contiene mai password o chiavi, e non va pubblicato insieme al sito.

## L'interfaccia

Forge è uno **strumento da studio**: pannelli affiancati, molte informazioni a vista, colore solo per ciò che è selezionato. Si distingue da Scope perché non ha menu laterale né riquadri arrotondati: le sezioni stanno in alto e lo spazio è diviso da linee sottili.

Il logo di Forge è un'incudine su fondo rame, sempre uguale qualunque sia la palette scelta. Dal design system restano Manrope, Inter e le tre palette. Ogni palette ha una versione chiara e una scura.

### Le schermate

La **Home** è la prima: elenca i progetti recenti con modello, cose da fare e ultima data. Unisce quelli della cartella dei progetti e quelli aperti altrove. Un progetto spostato o illeggibile resta nell'elenco e lo dice. Togliere una voce non tocca i file. La vista "Card" mostra l'inizio della pagina di ogni progetto: le miniature si creano una alla volta, stanno tra i file temporanei di Forge e si rifanno quando i file del progetto cambiano. Accanto c'è il progetto in preparazione, se la sua cartella non è ancora stata creata.

Poi le tre sezioni di lavoro:

1. **Modelli.** Filtri a sinistra, tabella ordinabile al centro, dettagli e anteprima a destra. Le date di verifica più vecchie di sei mesi sono evidenziate.
2. **Progetto.** A sinistra la base, la struttura della pagina e i moduli da aggiungere, con ricerca. Al centro l'anteprima per computer, tablet e telefono. A destra i dati del cliente e le cose da fare a mano. In basso una barra riassume lo stato e porta al primo dato mancante.
3. **Nuovo modello.** Il codice del progetto di partenza, con ogni valore originale barrato accanto al segnaposto che lo sostituisce, e l'elenco delle parti variabili da accendere o spegnere. Le parole che ripetono il nome del cliente nei testi sono sottolineate, da rileggere a mano.

### Il trascinamento

- Un modulo si trascina dall'elenco alla pagina o alla struttura. Le sezioni già presenti si riordinano allo stesso modo, in entrambi i posti.
- Una linea con il nome del modulo mostra dove finirà. Intestazione e apertura restano sempre in cima, il piè di pagina in fondo.
- Rilasciando fuori, o premendo Esc, non cambia niente.
- Vicino ai bordi la pagina scorre da sola.
- Senza trascinare: un clic aggiunge in fondo, le frecce spostano, Alt+Su e Alt+Giù spostano da tastiera, Canc toglie.

### Il codice dei blocchi

- **In Progetto**, il pulsante "Codice" (Ctrl+E) apre l'editor sotto la pagina, sul blocco scelto. La pagina si aggiorna mentre si scrive.
- Le modifiche valgono **solo per il progetto aperto**: il modello nella libreria non cambia. Un punto nella struttura segnala i blocchi modificati, e `forge.json` li elenca in `modificati`.
- "Salva nel modello" porta la modifica nella libreria, per i progetti successivi, e aumenta la versione del modello.
- **In Modelli**, "Modifica il codice" apre l'editor dei modelli e lavora direttamente sul modello.
- Se nel codice compare un segnaposto che non è tra i campi, Forge lo segnala.

### L'editor dei modelli

Si apre da "Crea un modello" e da "Modifica il codice". A sinistra i file, al centro codice e anteprima, a destra le parti variabili e la scheda.

- **Un modello nuovo parte già funzionante.** Una base `html` ha una pagina, i colori condivisi e i tre punti di innesto. Un modulo ha una sezione e il suo stile. Con altre tecnologie il modello parte vuoto.
- **Il codice** si salva con "Salva" (Ctrl+S), tutti i file insieme. L'anteprima mostra anche ciò che non è ancora salvato. Una scheda con errori non viene salvata e niente cambia.
- **File e parti variabili** cambiano subito. Un file eliminato va nel Cestino. Rinominando un file, la scheda lo segue; gli indirizzi scritti negli altri file no.
- In un modulo, un file nuovo può essere copiato nel progetto o inserito in un punto della base.
- Le immagini importate vengono alleggerite come quelle del cliente, e prendono un nome semplice.
- Un segnaposto scritto nel codice e non ancora previsto si aggiunge con un clic. Al contrario, un clic su una parte variabile la scrive nel codice.
- La chiave di una parte variabile non cambia quando se ne cambia il nome: i progetti la usano per ritrovare il dato.
- La versione aumenta una volta per ogni apertura dell'editor, non a ogni salvataggio. Un modello appena creato resta alla 1 finché non chiudi.

### Un progetto già creato

"Apri progetto" legge `forge.json` e usa il progetto stesso come base. Non rigenera niente:

- I nuovi moduli entrano nei punti di innesto rimasti nella pagina, dopo quelli presenti. Se un punto non c'è più, il frammento va in `da-inserire`.
- I moduli già presenti si vedono ma non si spostano, e i dati già scritti nella pagina non cambiano.
- Le spunte messe a mano in `DA-FARE.md` valgono, e le note aggiunte nel file restano.
- Prima di scrivere, Forge mostra i file che cambieranno e ne conserva una copia. Un file che esiste già non viene sovrascritto, e un errore a metà rimette tutto com'era.

### L'esportazione

"Esporta" sta accanto a "Crea progetto" e prende ciò che si vede sulla pagina. Vale anche per un progetto riaperto, con i moduli che si stanno aggiungendo.

- **Sito:** mancano `forge.json`, `DA-FARE.md`, la cartella `da-inserire`, i file con chiavi segrete e i commenti dei punti di innesto. Serve che i dati obbligatori ci siano; quelli facoltativi vuoti vengono elencati.
- **File unico:** stili, script, font e immagini entrano nella pagina. Ciò che la pagina non richiama direttamente, come altre pagine, resta fuori e viene elencato.
- **Blocco:** il codice dei moduli con i dati, i suoi file, `variabili.css` con ciò che prende dalla base, `prova.html` per vederlo e `LEGGIMI.txt`.
- **Immagine:** la pagina intera, larga 1280 punti o come un telefono. Blocco e immagine usano gli esempi dove manca un dato, e la finestra dice quali prima di salvare.
- Un file già presente si sostituisce solo dopo la conferma. Una cartella non viene mai sovrascritta.

### Gli archivi di modelli

Un archivio ZIP contiene una cartella per modello. All'importazione Forge confronta ogni modello con la libreria: quelli identici non si toccano, per quelli diversi si sceglie se tenere il proprio, sostituirlo (il vecchio va nel Cestino) o tenere entrambi. Un archivio che tenta di scrivere fuori dalla libreria viene rifiutato.

### Una consulenza di Scope

"Da Scope" legge l'archivio di ByStemo Scope in sola lettura.

- Nome, email, telefono, referente e sito del cliente riempiono `NOME_CLIENTE`, `EMAIL`, `TELEFONO`, `REFERENTE` e `SITO`.
- La base proposta è quella collegata al servizio. I moduli collegati a una funzionalità richiesta sono già scelti; quelli collegati solo al servizio si possono aggiungere.
- Le funzionalità senza un modello diventano voci di `DA-FARE.md`. Quelle rimandate con il cliente sono escluse.

### Cosa richiede in WPF

L'anteprima mostra la pagina vera, quindi serve WebView2, il componente di Windows basato su Edge. Per i modelli che non sono pagine HTML Forge mostra `anteprima.png` e l'elenco dei moduli da ordinare.

## Sicurezza dei file

- Forge non sovrascrive: se la cartella di destinazione contiene già qualcosa, si ferma e chiede.
- Prepara il progetto in una cartella temporanea e lo sposta solo a lavoro finito, così un errore non lascia progetti a metà.
- Un modello non può scrivere fuori dalla cartella del progetto.
- Un modello non esegue comandi. Eventuali installazioni stanno nei passaggi manuali.
- Salvando un modello vengono esclusi `.git`, `node_modules`, file `.env`, chiavi e cartelle di compilazione.

## Stato

**Versione 1.0.0, in prova:** Home con i progetti recenti, esportazione, archivi di modelli, logo proprio, guida breve.

**Versione 0.4.0:** modelli creati da zero dentro Forge, editor con file, parti variabili e anteprima.

**Versione 0.3.0:** logo e foto del cliente, immagini variabili in "Nuovo modello".

**Versione 0.2.0:** progetti riaperti per aggiungere moduli, collegamento con le consulenze di Scope.

**Versione 0.1.0**, la prima pubblicata: modifica del codice dei blocchi, le tre schermate, basi e moduli, segnaposto, innesti, `forge.json`, tre palette in chiaro e scuro, una base e quattro moduli in HTML.

**Dopo:** vedi la [tabella di marcia](tabella-di-marcia.md).

## Da dove vengono i contenuti

La libreria la costruisce chi usa Forge, dai propri lavori. I modelli inclusi sono solo esempi: non è prevista una raccolta By Stemo da pubblicare.

I siti in `Siti Attività` sono pagine HTML singole, e cinque riguardano ristorazione e gastronomia. Condividono hero, contatti telefonici e colori raccolti in `:root`; alcuni hanno anche menu, galleria e recensioni. La prima base naturale è quindi una **Vetrina per locali** in HTML, senza strumenti da installare.

Il primo adattamento va fatto con attenzione: oggi ogni sito usa nomi di colore propri (`--red`, `--blood`, `--coral`), da ricondurre a quelli condivisi.

Vanno riletti anche i testi: in "Il Regno della Pizza" i dati si sostituiscono senza problemi, ma restano frasi come "il regno dei condimenti", scritte per quel cliente. "Nuovo modello" segnala le parole del nome che compaiono altrove nella pagina.

Verifica fatta su quel sito, in memoria e senza modificarlo: nome, telefono e colore resi variabili e poi ricompilati con i valori originali danno un file identico; con un altro cliente il vecchio nome non compare più.
