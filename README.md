# Cursus

Applicazione web dimostrativa che raccoglie due strumenti nello stesso progetto:

- **Cursus Access**: aiuta pazienti e Regioni a seguire il percorso di un nuovo
  farmaco, dall'approvazione di AIFA alla disponibilità nella propria Regione.
  La Regione trova le carte già pronte (scheda per il prontuario, nota, spiegazione
  per i pazienti), il paziente vede a che punto è la sua cura e quali studi clinici
  sono aperti su ClinicalTrials.gov.
- **Cursus Verify** ("Compro online: è sicuro?"): controlla un link, il testo
  di un annuncio o uno screenshot e risponde con un semaforo (verde, giallo,
  rosso), l'elenco dei controlli fatti e, se serve, una segnalazione già pronta.

L'AI gira in locale con Ollama: nessun testo viene inviato a servizi AI esterni.
Le azioni che usano l'AI sono segnate con le stelline ✦.

> Le cure e gli atti citati sono reali e hanno tutti la loro fonte; pazienti,
> anagrafiche regionali, farmacie e siti `*.example` sono inventati.
> L'app è pensata per dimostrazioni, non per uso clinico.

## Provare la demo senza installare nulla

Per chi deve solo vedere la demo non servono né .NET né Ollama:

1. scarica lo zip del tuo sistema (`Cursus-win-x64.zip`, `Cursus-osx-arm64.zip`
   per i Mac con chip Apple, `Cursus-osx-x64.zip`, `Cursus-linux-x64.zip`);
2. scompatta lo zip e avvia `CursusVerify` (su Windows `CursusVerify.exe`);
   - su macOS e Linux, la prima volta, dal terminale nella cartella:
     `chmod +x CursusVerify` e poi `./CursusVerify`;
   - su macOS, se il sistema blocca un programma scaricato da Internet:
     `xattr -d com.apple.quarantine CursusVerify`;
3. apri **http://localhost:5219** nel browser.

Gli zip li crea `.\pubblica.ps1` (vedi [Creare gli zip](#creare-gli-zip)).

### Le risposte dell'AI registrate

Le risposte dell'AI usate negli esempi della demo sono state **generate con il
modello reale** (`qwen3-vl:4b-instruct` su Ollama) e salvate in `Data/risposte-ai/`
(e in `Data/cache-studi/` per gli studi clinici). Quando la stessa domanda torna,
l'app mostra per circa 1 secondo l'attesa dell'AI e poi la risposta salvata:
così la demo si vede uguale anche su un computer senza Ollama.

Se Ollama è acceso, le domande nuove (un annuncio scritto a mano, una determina
allegata) vanno al modello vero; la risposta non viene salvata. Se Ollama non c'è,
per le domande nuove l'app usa le sole regole.

## Tecnologie

| Parte | Tecnologia |
|---|---|
| Backend | C# su **ASP.NET Core Minimal API**, **.NET 10** (`net10.0`) |
| Lettura PDF | pacchetto NuGet [PdfPig](https://github.com/UglyToad/PdfPig) 0.1.16 (unica dipendenza esterna) |
| AI locale | [Ollama](https://ollama.com) con il modello `qwen3-vl:4b-instruct` (testo e immagini) |
| Dati esterni | API v2 di [ClinicalTrials.gov](https://clinicaltrials.gov) per gli studi clinici; pagine pubbliche della [Gazzetta Ufficiale](https://www.gazzettaufficiale.it) per gli avvisi AIFA |
| Frontend | HTML, CSS e JavaScript puri, serviti da `wwwroot/`; nessun framework e nessun passo di build |
| Persistenza | file JSON in `Data/`, `localStorage` e `sessionStorage` nel browser |

## Avviare dal codice

Requisiti:

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (va bene anche un SDK
  più recente, purché sia installato il runtime ASP.NET Core 10);
- **facoltativo**: [Ollama](https://ollama.com/download), solo per le domande
  nuove all'AI (gli esempi hanno già le risposte registrate);
- connessione Internet per la ricerca degli studi su ClinicalTrials.gov e per il
  controllo degli avvisi in Gazzetta (senza rete gli studi già cercati restano
  disponibili da `Data/cache-studi/`).

Passi:

```bash
git clone https://github.com/mariachiaravoltaggio/CursusHackhatlon.git
cd CursusHackhatlon
ollama pull qwen3-vl:4b-instruct   # facoltativo
dotnet run
```

Al primo avvio `dotnet` scarica i pacchetti NuGet. L'app si apre su
**http://localhost:5219**.

### Creare gli zip

Da PowerShell, nella cartella del progetto:

```powershell
.\pubblica.ps1                    # Windows, macOS (Apple e Intel), Linux
.\pubblica.ps1 -Sistemi win-x64   # solo Windows
```

Gli zip finiscono in `pubblicazione/` (escluso da git): contengono l'app, il
runtime .NET, `Data/` e `wwwroot/`. Si possono allegare a una release su GitHub.

## Le cure di esempio

| Cura | Situazione al 30 novembre 2026 |
|---|---|
| **depemokimab** (asma severo) | rimborso approvato dal consiglio di amministrazione di AIFA il 18/11/2026, avviso in Gazzetta atteso |
| **elinzanetant** (vampate da terapia ormonale per tumore al seno) | rimborso approvato il 18/11/2026, avviso in Gazzetta atteso |
| **zanidatamab** (tumore delle vie biliari HER2+) | avviso in Gazzetta n. 269 del 18/11/2026, rimborsato dal 19/11/2026; nessun atto della Regione Lazio (verificato il 30/11/2026) |
| **tirzepatide** (diabete di tipo 2) | caso reale concluso: determina in Gazzetta n. 44 del 22/02/2025 e atti di 8 Regioni |

Per le cure non ancora pubblicate l'app controlla da sola gli avvisi AIFA nei
numeri della Gazzetta degli ultimi 30 giorni. La determina pubblicata si allega
a mano (PDF o testo).

## Pagine

| Indirizzo | Cosa c'è |
|---|---|
| `http://localhost:5219/` | reindirizza a Cursus Access |
| `http://localhost:5219/access/` | **Cursus Access** |
| `http://localhost:5219/index.html` | **Cursus Verify** |
| `http://localhost:5219/presentazione/` | **la presentazione** del progetto (anche dal pulsante in alto a destra); frecce per spostarsi, Esc per uscire |
| `http://localhost:5219/?q=<link o testo>` | Cursus Verify con la verifica già avviata |
| `http://localhost:5219/registro/` | elenco simulato delle farmacie autorizzate |
| `http://localhost:5219/sim/<sito>.example/` | siti di farmacie simulati, per provare Verify |

### Provare Cursus Verify con i siti simulati

Incolla uno di questi indirizzi nella casella di Verify:

| Sito | Risultato atteso |
|---|---|
| `farmacia-del-corso.example` | verde |
| `farmacia-sole.example` | giallo |
| `farmaci-rapidi-shop.example` | rosso |

Il backend non scarica mai siti reali: legge solo le pagine in `wwwroot/sim/`.

## Configurazione

Senza configurazione valgono i valori predefiniti. Si cambiano in
`appsettings.json`:

```json
"Urls": "http://localhost:5219",
"Ollama": {
  "Url": "http://localhost:11434/",
  "ModelloTesto": "qwen3-vl:4b-instruct",
  "ModelloImmagini": "qwen3-vl:4b-instruct",
  "Risposte": "registrate",
  "AttesaSecondi": 1
}
```

- `Risposte`: `registrate` (predefinito) riusa le risposte salvate e non salva
  le domande nuove; `registra` salva anche le risposte nuove (per preparare gli
  esempi della demo); `vere` chiede sempre al modello e aggiorna quelle salvate.
- `AttesaSecondi`: quanto dura l'attesa prima di una risposta salvata.

## Struttura del progetto

```text
Cursus/
├── Program.cs              avvio, servizi e tutti gli endpoint /api/...
├── Verificatore.cs         logica di Cursus Verify
├── Access.cs               lettura delle determine e pacchetto della Regione
├── Studi.cs                ricerca e spiegazione degli studi clinici
├── Riuso.cs                nota della Regione, da zero o dall'atto di un'altra Regione
├── Gazzetta.cs             controllo degli avvisi AIFA in Gazzetta Ufficiale
├── Ollama.cs               collegamento al modello AI locale e risposte registrate
├── pubblica.ps1            crea gli zip pronti da avviare
├── CursusVerify.csproj
├── Data/
│   ├── percorsi.json       le cure in percorso
│   ├── caso-reale.json     tirzepatide: tappe e atti delle Regioni
│   ├── determine/          testo delle determine pubblicate, una per cura
│   ├── risposte-ai/        risposte del modello registrate
│   └── cache-studi/        studi clinici e loro spiegazioni
└── wwwroot/                frontend statico
    ├── access/             Cursus Access
    ├── index.html          Cursus Verify
    ├── registro/           elenco simulato delle farmacie
    ├── sim/                siti simulati
    ├── presentazione/      la presentazione, a tutto schermo
    └── cursus.css, shell.css, info.js, italia.json
```

I file in `Data/` letti a ogni richiesta (per esempio `percorsi.json`,
`caso-reale.json`, `anagrafiche.json`) si possono modificare senza riavviare;
quelli caricati all'avvio (`malattie.json`, `pazienti.json`, `registro.json`,
`regole.json`) richiedono un riavvio.

## Documentazione

Le guide dettagliate su frontend, backend, dati ed endpoint sono:

- [GUIDA_CURSUS_ACCESS.md](wwwroot/GUIDA_CURSUS_ACCESS.md)
- [GUIDA_CURSUS_VERIFY.md](wwwroot/GUIDA_CURSUS_VERIFY.md)

## Fonti dei dati

Cursus usa solo fonti pubbliche. Nessun dato, testo o immagine viene dagli
organizzatori dell'evento.

### Servizi interrogati dall'app

| Fonte | Come la usa | Indirizzo |
|---|---|---|
| [ClinicalTrials.gov](https://clinicaltrials.gov), API v2 (U.S. National Library of Medicine) | cerca gli studi clinici in reclutamento in Italia per la malattia scelta (`filter.overallStatus=RECRUITING`, `query.locn=Italy`, `query.cond=<malattia in inglese>`, fino a 40 risultati). L'ultima risposta resta in `Data/cache-studi/` per l'uso senza rete | `https://clinicaltrials.gov/api/v2/studies`; scheda di uno studio: `https://clinicaltrials.gov/study/<codice NCT>` |
| [Gazzetta Ufficiale](https://www.gazzettaufficiale.it), Serie Generale | non ha un'API: l'app legge le pagine pubbliche dei numeri degli ultimi 30 giorni e cerca gli avvisi AIFA con il nome delle cure in attesa di pubblicazione | `https://www.gazzettaufficiale.it` |
| Ollama, sul computer | modello AI locale; nessun testo viene inviato a servizi esterni | `http://localhost:11434` |

### Dati raccolti dal team

Ogni dato ha nel file il link alla pagina da cui viene. Situazione al 30 novembre 2026.

| Fonte | Cosa | Dove nel progetto |
|---|---|---|
| [EMA](https://www.ema.europa.eu), schede EPAR | parere del CHMP e autorizzazione europea di tirzepatide, depemokimab, elinzanetant e zanidatamab | `Data/percorsi.json`, `Data/caso-reale.json` |
| [AIFA](https://www.aifa.gov.it) | esiti del consiglio di amministrazione (18/11/2026) e della commissione scientifico-economica, comunicati, determina sullo zanidatamab, attivazione della prescrizione informatizzata (Nota 100), registri di monitoraggio | `Data/percorsi.json`, `Data/caso-reale.json` |
| [Gazzetta Ufficiale](https://www.gazzettaufficiale.it) | determina AIFA n. 223/2025 sulla tirzepatide (GU n. 44 del 22/02/2025) e avvisi AIFA | `Data/determine/`, `Data/caso-reale.json` |
| Siti istituzionali e bollettini di 8 Regioni: Lombardia, Puglia, Veneto, Sicilia, Sardegna, Lazio, Emilia-Romagna, Calabria | atti regionali sulla tirzepatide (note, decreti, gare, aggiornamenti del prontuario) | `Data/caso-reale.json` |
| ISTAT, elaborazione openpolis (CC BY) | confini delle Regioni per la cartina | `wwwroot/italia.json` |

Nella determina il nome commerciale e l'azienda sono sostituiti dal principio
attivo e da "[azienda titolare]"; il resto è il testo pubblicato.

### Fonti citate nella presentazione

- [art. 10 DL 158/2012](https://www.normattiva.it/uri-res/N2Ls?urn:nir:stato:decreto.legge:2012-09-13;158~art10) (Normattiva)
- [Indagine sui prontuari terapeutici regionali, GRHTA 2024](https://pmc.ncbi.nlm.nih.gov/articles/PMC10949060/)
- [Osservatorio Regional Access 2026](https://www.lapresse.it/salute/sanita/2026/06/23/farmaci-attese-fino-a-4-volte-piu-lunghe-tra-una-regione-e-laltra/) (LaPresse)

### Dati simulati

Sono inventati: i pazienti e le loro cartelle (`Data/pazienti.json`), le
anagrafiche regionali (`Data/anagrafiche.json`), l'elenco delle farmacie
autorizzate (`Data/registro.json`) e i siti `*.example` in `wwwroot/sim/`.
Nel prodotto, Verify userebbe l'elenco ufficiale del Ministero della Salute
delle farmacie autorizzate alla vendita online.

## Licenze

Progetto realizzato per un hackathon con finalità esclusivamente non commerciali.
I diritti sul progetto spettano ai componenti del Team.

| Cosa | Licenza |
|---|---|
| Codice sorgente del Team | [PolyForm Noncommercial License 1.0.0](https://polyformproject.org/licenses/noncommercial/1.0.0) (file [LICENSE](LICENSE)) |
| Documentazione, testi, grafiche e altri materiali originali del Team (compresi le pagine e le immagini in `wwwroot/`, i dati di esempio inventati in `Data/`) | [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/deed.it) (file [LICENSE-DOCS](LICENSE-DOCS)) |

### Componenti di terzi

Restano soggetti alle proprie licenze e ai propri termini d'uso.

| Componente | Uso nel progetto | Licenza / fonte |
|---|---|---|
| [PdfPig](https://github.com/UglyToad/PdfPig) 0.1.16 | lettura dei PDF delle determine | Apache 2.0 |
| [.NET](https://github.com/dotnet/runtime) e [ASP.NET Core](https://github.com/dotnet/aspnetcore) 10 | piattaforma dell'app; il runtime è incluso negli zip della release | MIT |
| [Ollama](https://github.com/ollama/ollama) | esecuzione locale del modello AI (non incluso nel repository) | MIT |
| [Qwen3-VL-4B-Instruct](https://huggingface.co/Qwen/Qwen3-VL-4B-Instruct) | modello AI locale (non incluso); le risposte registrate in `Data/risposte-ai/` sono generate da questo modello | Apache 2.0 |
| [ClinicalTrials.gov](https://clinicaltrials.gov) (API v2) | dati degli studi clinici, copia in `Data/cache-studi/` | dati pubblici della U.S. National Library of Medicine, secondo i [termini d'uso](https://clinicaltrials.gov/about-site/terms-conditions) del sito |
| Confini regionali in `wwwroot/italia.json` | cartina delle Regioni | ISTAT, elaborazione openpolis, CC BY |
| Atti di EMA, AIFA, Gazzetta Ufficiale e Regioni | date e testi delle cure di esempio | atti pubblici, citati con la loro fonte (vedi [Fonti dei dati](#fonti-dei-dati)) |

I nomi delle farmacie, dei siti `*.example`, dei pazienti e delle anagrafiche
regionali sono inventati. Non sono stati usati dati, testi o immagini forniti
dagli organizzatori dell'evento.
