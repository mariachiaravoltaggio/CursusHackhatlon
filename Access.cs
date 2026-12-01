using System.Text;
using System.Text.RegularExpressions;

namespace CursusVerify;

public record RichiestaDetermina(string? Testo);

/// <summary>Ciò che la Regione pubblica nell'area pazienti, dopo averlo riletto.</summary>
public record Pubblicazione(string? Farmaco, string? InParoleSemplici, List<string>? DaPreparare, string? Regione, DateTime? Quando = null);

/// <summary>Ciò che l'AI legge nella determina. I campi mancanti valgono "non indicato".</summary>
public record Lettura(
    string Farmaco, string PrincipioAttivo, string Indicazione, string ClasseRimborso,
    string RegimeFornitura, string ChiPrescrive, List<string> Criteri, string InParoleSemplici);

public record Scheda(
    Lettura Dati,
    bool RegistroAifa, bool PianoTerapeutico, string? DurataPiano, bool Innovativo,
    string? NotaAifa, bool Pht,
    List<string> DaPreparare,     // per il paziente, insieme al medico
    string BozzaProntuario,        // testo pronto da portare in commissione
    string Fonte,                  // "ai" | "regole"
    List<string>? DaConfermare = null,   // solo per il pacchetto anticipato: ciò che dirà la determina
    bool Anticipato = false,
    List<AzioneRegione>? Azioni = null); // i passi della Regione, spiegati

/// <summary>Un passo che tocca alla Regione. Tipo: "documento" (Cursus lo prepara), "decisione" (la prende la Regione), "esterno" (si fa altrove).</summary>
public record AzioneRegione(string Chiave, string Titolo, string Spiegazione, string Tipo, string? Vai = null);

public record TestoSemplice(string? Testo);

/// <summary>Ciò che si sa prima della pubblicazione, dall'esito pubblico del consiglio di amministrazione di AIFA.</summary>
public record Anticipazione(
    string IndicazioneTesto, string Classe, bool Pht, string Regime, bool Piano, bool Registro, bool Innovativo,
    string? Nota, string? Prescrittori, string DataCda, List<string> DaConfermare, string FonteEsito, string UrlEsito);

// Caso reale: solo date e atti pubblici, ciascuno con la sua fonte.
public record Tappa(DateOnly Data, string Evento, string Fonte, string Url, string? Fase = null, bool Access = false);
// Fatti: i passi del pacchetto (chiavi di AzioneRegione) che questo atto ha già coperto.
public record AttoRegione(string Regione, string Atto, DateOnly Data, string Url, string? Tipo = null, string? Avviso = null, string? UrlAvviso = null,
    List<string>? Fatti = null);
public record CasoReale(string Titolo, string PrincipioAttivo, DateOnly Gazzetta, List<Tappa> Tappe, List<AttoRegione> Regioni, string? Nota, string? NotaRegioni);

// Le cure in percorso: casi reali, ogni tappa con la sua fonte. Quelle con "anticipazione" hanno il rimborso
// approvato da AIFA ma non ancora pubblicato; la tirzepatide è già in Gazzetta e ha gli atti delle Regioni.
public record TappaPercorso(DateOnly Data, string Evento, string? Fase, string? Fonte = null, string? Url = null);
public record Percorso(string Chiave, string PrincipioAttivo, string Indicazione, string Stato, string Azione, bool Urgente, string? Prossima, List<TappaPercorso> Tappe, string? Malattia = null, string? PerIlPaziente = null, Anticipazione? Anticipazione = null,
    string? NomeCommerciale = null,    // usato per riconoscere la cura nell'avviso in Gazzetta
    InGazzetta? InGazzetta = null,     // cura già pubblicata: estremi della Gazzetta e della determina
    List<NessunAtto>? NessunAtto = null);   // Regioni per cui si è verificato che non c'è ancora un atto

/// <summary>Dove e quando la cura è stata pubblicata. SoloAvviso: dal 2025 in Gazzetta esce solo l'avviso, la determina è su TrovaNormeFarmaco.</summary>
public record InGazzetta(int NumeroGazzetta, DateOnly DataGazzetta, string Determina, DateOnly DataDetermina, string Url, bool SoloAvviso);
/// <summary>Una verifica fatta a mano: per questa Regione, a quella data, non risulta nessun atto sulla cura.</summary>
public record NessunAtto(string Regione, DateOnly VerificatoIl, string Fonte, string Url);


/// <summary>
/// Cursus Access: dalla determina pubblicata in Gazzetta alle carte pronte.
/// L'AI legge e riscrive in parole semplici; gli obblighi (registro, piano terapeutico, innovatività)
/// si ricavano dal testo con regole fisse, così non possono essere inventati.
/// Non decide chi può ricevere il farmaco: quello resta al medico.
/// </summary>
public partial class Access(Ollama ollama)
{
    private const string NonIndicato = "non indicato";

    private const string Schema = """
        {"type":"object",
         "required":["farmaco","principioAttivo","indicazione","classeRimborso","regimeFornitura","chiPrescrive","criteri","inParoleSemplici"],
         "properties":{
           "farmaco":{"type":"string"},"principioAttivo":{"type":"string"},"indicazione":{"type":"string"},
           "classeRimborso":{"type":"string"},"regimeFornitura":{"type":"string"},"chiPrescrive":{"type":"string"},
           "criteri":{"type":"array","items":{"type":"string"}},"inParoleSemplici":{"type":"string"}}}
        """;

    private const string Istruzioni =
        "Leggi la determina sul rimborso di un farmaco e compila i campi richiesti, in italiano. " +
        "Copia i dati dal testo senza inventare nulla: se un dato manca scrivi 'non indicato'. " +
        "'farmaco' = nome del medicinale; 'principioAttivo'; 'indicazione' = per quale malattia e quali pazienti è rimborsato; " +
        "'classeRimborso' = classe di rimborsabilità; 'regimeFornitura' = tipo di ricetta richiesto; " +
        "'chiPrescrive' = quali medici o centri possono prescriverlo; 'criteri' = elenco dei criteri di eleggibilità, uno per voce. " +
        "'inParoleSemplici' = tre o quattro frasi brevi rivolte a un paziente, senza sigle e senza termini tecnici: " +
        "(1) per quali persone è rimborsato, riportando TUTTE le condizioni dell'indicazione senza toglierne nessuna; " +
        "(2) chi lo può prescrivere; (3) quali passaggi servono per averlo (visita, piano terapeutico, registro). " +
        "Scrivi un testo discorsivo, senza elenchi numerati, in terza persona (\"Il farmaco è rimborsato per...\"): " +
        "non scrivere mai \"ti viene rimborsato\" o \"devi\". " +
        "Parla di piano terapeutico, registro o centri specialistici SOLO se la determina li prevede espressamente; " +
        "se c'è un registro, la scheda la compila il medico, non il paziente. " +
        "Se la determina cita una Nota AIFA, di' che il rimborso segue le condizioni di quella Nota, verificate dal medico. " +
        "Non aggiungere giudizi sul farmaco e non dire che funziona o che aiuta. " +
        "Non dare consigli medici e non dire al lettore se il farmaco fa per lui: chiudi invitando a parlarne con il proprio medico.";

    [GeneratedRegex(@"medicinale[^«\n]*«([^»]+)»", RegexOptions.IgnoreCase)]
    private static partial Regex RxFarmaco();
    // "principio attivo: …" oppure "medicinale per uso umano, a base di …"
    [GeneratedRegex(@"(?:principio attivo:|a\s+base\s+di)\s*([^)\n,;«»“”""]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RxPrincipio();
    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex RxFrasi();
    [GeneratedRegex(@"nota\s+AIFA:?\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex RxNota();
    [GeneratedRegex(@"indicazion[ei]\s+terapeutic[ah]e?[^:\n]*:\s*([^\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RxIndicazione();
    [GeneratedRegex(@"classe di rimborsabilit[àa]:?\s*([^\n.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RxClasse();
    [GeneratedRegex(@"(prescrizione medica[^,\n:(]*)", RegexOptions.IgnoreCase)]
    private static partial Regex RxRegime();
    // "classe di rimborsabilita': A;" oppure "Classe di rimborsabilità" con "H" a capo: vale la prima confezione elencata.
    [GeneratedRegex(@"(?i:classe di rimborsabilit(?:à|a'?))\s*:?\s*([AHC])\b")]
    private static partial Regex RxClasseFissa();
    // Articolo sulla fornitura: "… è la seguente: medicinale soggetto a … (RR)."
    [GeneratedRegex(@"(?i:classificazione\s+ai\s+fini\s+della\s+fornitura\s+del\s+medicinale)[\s\S]*?seguente:\s*([\s\S]+?\([A-Z]{2,6}\))")]
    private static partial Regex RxRegimeFisso();
    [GeneratedRegex(@"\s+")]
    private static partial Regex RxSpazi();
    [GeneratedRegex(@"su prescrizione di\s+([^\n(.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RxChi();
    [GeneratedRegex(@"criteri di eleggibilit[àa]:\s*([^\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RxCriteri();
    [GeneratedRegex(@"piano terapeutico della durata di\s+([^,.\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RxDurata();
    [GeneratedRegex(@"\s*\([A-Z]{2,6}\)")]
    private static partial Regex RxSigla();
    [GeneratedRegex(@"(?<=^|\s)\(?\d[).]\s+")]
    private static partial Regex RxNumeri();
    [GeneratedRegex(@"\bnon\s+(?:è\s+)?(?:soggett\w+\s+a|previst\w+|riconosciut\w+)[^.\n]{0,40}", RegexOptions.IgnoreCase)]
    private static partial Regex RxNegazioni();

    // Una determina già letta non si rilegge: la seconda volta la risposta è immediata.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Scheda> GiaLette = new();

    public async Task<Scheda> Analizza(string testo, CancellationToken ct)
    {
        if (GiaLette.TryGetValue(testo, out var pronta)) return pronta;
        var scheda = await Leggi(testo, ct);
        if (scheda.Fonte == "ai") GiaLette[testo] = scheda;
        return scheda;
    }

    private async Task<Scheda> Leggi(string testo, CancellationToken ct)
    {
        var lettura = await ollama.ChiediJson<Lettura>(Istruzioni, Riduci(testo), Schema, ct);
        var fonte = lettura is null ? "regole" : "ai";
        lettura = Completa(lettura, testo);

        // Obblighi: cercati nel testo, tolte le frasi che li negano ("non è soggetto a piano terapeutico").
        var t = RxNegazioni().Replace(testo.ToLowerInvariant(), " ");
        var registro = t.Contains("registro di monitoraggio") || t.Contains("registro aifa");
        var piano = t.Contains("piano terapeutico");
        var innovativo = t.Contains("innovativ");
        var durata = RxDurata().Match(testo) is { Success: true } d ? d.Groups[1].Value.Trim() : null;
        var limitativa = t.Contains("limitativa") || t.Contains("centri ospedalieri") || t.Contains("specialist");
        var nota = RxNota().Match(testo) is { Success: true } n ? n.Groups[1].Value : null;
        var pht = testo.Contains("PHT") || t.Contains("prontuario della distribuzione diretta");

        // Controllo sull'AI: via le frasi che parlano di obblighi assenti dalla determina,
        // e via i "criteri" se il testo non ne elenca (in quel caso stanno nella Nota AIFA).
        var vietate = new List<string>();
        if (!registro) vietate.Add("registro");
        if (!piano) vietate.Add("piano terapeutico");
        if (!innovativo) vietate.Add("innovativ");
        var frasi = RxFrasi().Split(lettura.InParoleSemplici)
            .Where(f => !vietate.Any(v => f.Contains(v, StringComparison.OrdinalIgnoreCase)));
        lettura = lettura with
        {
            InParoleSemplici = string.Join(" ", frasi),
            Criteri = t.Contains("criteri di eleggibilit") ? lettura.Criteri : []
        };

        return Componi(lettura, registro, piano, durata, innovativo, nota, pht, limitativa, fonte);
    }

    private const string SchemaSemplice = """{"type":"object","required":["testo"],"properties":{"testo":{"type":"string"}}}""";
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Scheda> Anticipate = new();

    /// <summary>
    /// Il pacchetto anticipato: AIFA ha approvato il rimborso ma la determina non è ancora pubblicata.
    /// I dati vengono dall'esito pubblico del consiglio di amministrazione; ciò che l'esito non dice
    /// resta "da confermare" e si completa alla pubblicazione.
    /// </summary>
    public async Task<Scheda> Anticipa(Percorso p, CancellationToken ct)
    {
        if (Anticipate.TryGetValue(p.Chiave, out var pronta)) return pronta;
        var a = p.Anticipazione!;
        var limitativa = a.Regime.Contains("limitativa", StringComparison.OrdinalIgnoreCase);
        var prescrittori = a.Prescrittori ?? "da confermare nella determina";

        var fatti =
            $"Farmaco: {p.PrincipioAttivo}\nPer chi è approvato il rimborso: {a.IndicazioneTesto}\n" +
            $"Stato: AIFA ha approvato il rimborso il {a.DataCda}. Il rimborso NON è ancora attivo: lo sarà dal giorno dopo l'avviso in Gazzetta Ufficiale, atteso nelle prossime settimane.\n" +
            $"Chi lo prescriverà: {prescrittori}\n" +
            (a.Piano ? "Servirà un piano terapeutico compilato dallo specialista.\n" : "") +
            (a.Registro ? "Il medico dovrà compilare una scheda nel registro AIFA.\n" : "");
        var risposta = await ollama.ChiediJson<TestoSemplice>(
            "Scrivi per un paziente quattro frasi brevi, in italiano semplice, senza sigle e senza termini tecnici, usando solo i fatti dati. " +
            "Di' per quali persone è stato approvato il rimborso, riportando tutte le condizioni; che il rimborso non è ancora attivo e quando lo sarà; chi lo prescriverà. " +
            "Scrivi in terza persona (\"Il farmaco...\"), mai \"devi\" o \"ti\". Non dire che il farmaco funziona o che aiuta. " +
            "Non citare nomi commerciali né aziende. Chiudi invitando a parlarne con il proprio medico.",
            fatti, SchemaSemplice, ct);
        var fonte = risposta?.Testo is { Length: > 40 } ? "ai" : "regole";
        var semplice = fonte == "ai"
            ? RxNumeri().Replace(risposta!.Testo!, "").Trim()
            : $"AIFA ha approvato il rimborso di questo farmaco il {a.DataCda}, per persone con condizioni precise. Il rimborso non è ancora attivo: lo sarà dopo l'avviso in Gazzetta Ufficiale. " +
              $"Lo prescriverà: {prescrittori}. Per sapere se può riguardare il proprio caso conviene parlarne con il medico.";

        var lettura = new Lettura(p.PrincipioAttivo, p.PrincipioAttivo, a.IndicazioneTesto,
            a.Classe, a.Regime, prescrittori, [], semplice);
        var scheda = Componi(lettura, a.Registro, a.Piano, null, a.Innovativo, a.Nota, a.Pht, limitativa, fonte, a);
        if (fonte == "ai") Anticipate[p.Chiave] = scheda;
        return scheda;
    }

    private static Scheda Componi(Lettura lettura, bool registro, bool piano, string? durata, bool innovativo, string? nota, bool pht,
        bool limitativa, string fonte, Anticipazione? anticipo = null)
    {
        var daPreparare = new List<string>
        {
            limitativa
                ? "Chiedi al tuo medico di famiglia se questa cura può riguardarti: a decidere è lo specialista."
                : "Chiedi al tuo medico se questa cura può riguardarti: a decidere è lui."
        };
        if (anticipo is not null)
            daPreparare.Insert(0, "Il rimborso non è ancora attivo: lo sarà dal giorno dopo l'avviso in Gazzetta Ufficiale. Intanto ci si può preparare.");
        if (limitativa)
            daPreparare.Add($"Serve una visita da chi può prescriverlo: {lettura.ChiPrescrive}. L'elenco dei centri lo pubblica la tua Regione.");
        daPreparare.Add("Porta alla visita: tessera sanitaria, esami e referti recenti, elenco delle terapie già fatte.");
        if (nota is not null)
            daPreparare.Add($"Il rimborso segue le condizioni della Nota AIFA {nota}: è il medico a verificarle e a compilare la scheda di prescrizione.");
        if (registro)
            daPreparare.Add("Il medico del centro compila la tua scheda nel registro AIFA: tu non devi fare nulla, ma senza quella scheda il farmaco non può essere dato.");
        if (piano)
            daPreparare.Add($"Riceverai un piano terapeutico{(durata is null ? "" : $" valido {durata}")}: segna la scadenza, perché va rinnovato con una nuova visita.");

        var bozza = ScriviBozza(lettura, registro, piano, durata, innovativo, nota, pht);
        if (anticipo is not null)
        {
            const string avviso = "ANTICIPATA · Preparata prima dell'avviso in Gazzetta Ufficiale, dall'esito del consiglio di amministrazione di AIFA. Da confermare sulla determina.\n\n";
            bozza = avviso + bozza;
        }

        // I passi della Regione, nell'ordine dell'iter. "Vai" dice a quale tappa del pacchetto appartiene ciascuno:
        // dati -> scheda per il prontuario -> nota della Regione -> pazienti. Senza "Vai" si fa fuori da Cursus.
        var azioni = new List<AzioneRegione>
        {
            new("dati", "Controllare i dati del farmaco",
                (anticipo is not null ? "I dati vengono dall'esito di AIFA" : "I dati vengono dalla determina") +
                ": tutte le carte nascono da qui, quindi un errore si ripeterebbe ovunque. Confrontali con la fonte.", "documento", "dati"),
            new("prontuario", "Aggiornare il prontuario regionale",
                (innovativo ? "Non blocca la disponibilità, ma va fatto. " : "") +
                "Il prontuario è l'elenco dei farmaci utilizzabili nella Regione. Lo aggiorna una commissione, che decide su una scheda: Cursus l'ha già compilata.", "documento", "scheda")
        };
        if (innovativo)
            azioni.Add(new("innovativo", "Renderlo disponibile subito",
                "È riconosciuto come innovativo: per legge va reso disponibile ai pazienti senza aspettare l'aggiornamento del prontuario regionale. La Regione lo scrive nella sua nota.", "decisione", "nota"));
        azioni.Add(nota is not null
            ? new("prescrittori", "Dire a medici e farmacie chi può prescrivere e come",
                $"Le regole sono quelle della Nota AIFA {nota}, uguali in tutta Italia: può prescrivere chi la Nota indica, senza limiti aggiuntivi. La Regione lo comunica con la sua nota.", "documento", "nota")
            : limitativa
            ? new("prescrittori", "Scegliere i centri che possono prescrivere",
                $"La ricetta è limitativa: può prescrivere solo chi lavora nei centri indicati dalla Regione ({lettura.ChiPrescrive}). La Regione sceglie i centri e li comunica con la sua nota.", "decisione", "nota")
            : new("prescrittori", "Dire a medici e farmacie chi può prescrivere e come",
                "La Regione comunica ai medici le regole di prescrizione con la sua nota.", "documento", "nota"));
        if (pht)
            azioni.Add(new("canale", "Decidere come il farmaco arriva al paziente",
                "Il farmaco è nel prontuario della distribuzione diretta (PHT). La Regione sceglie il canale: in farmacia con la ricetta, in farmacia per conto dell'azienda sanitaria, oppure consegna diretta dall'ospedale. La scelta si scrive nella nota.", "decisione", "nota"));
        if (piano)
            azioni.Add(new("piano", "Dire ai centri come compilare il piano terapeutico",
                "Lo specialista compila un piano terapeutico per ogni paziente. La Regione indica ai centri quale modello usare e come rinnovarlo.", "decisione", "nota"));
        azioni.Add(new("pazienti", "Pubblicare la spiegazione per i pazienti",
            "Quando le regole sono decise, la Regione le spiega a chi non è del mestiere: chi prescrive, cosa portare alla visita. I pazienti la leggono nella loro area.", "documento", "pazienti"));
        if (registro)
            azioni.Add(new("registro", "Abilitare i centri al registro di AIFA",
                "Senza abilitazione i medici non possono compilare la scheda del paziente, e il farmaco non può essere dato. Si fa sul portale di AIFA.", "esterno"));
        azioni.Add(new("acquisto", "Avviare l'acquisto",
            "La centrale acquisti regionale apre la procedura. I tempi della gara non dipendono da Cursus.", "esterno"));

        return new Scheda(lettura, registro, piano, durata, innovativo, nota, pht, daPreparare,
            bozza, fonte, anticipo?.DaConfermare, anticipo is not null, azioni);
    }

    /// <summary>
    /// Una determina vera ha pagine di premesse ("Visto...") e decine di confezioni identiche:
    /// al modello locale diamo il titolo, il dispositivo e una sola parte delle confezioni.
    /// Le regole sugli obblighi lavorano comunque sul testo completo.
    /// </summary>
    private static string Riduci(string testo)
    {
        if (testo.Length <= 6000) return testo;
        var inizio = testo.IndexOf("Determina:", StringComparison.OrdinalIgnoreCase);
        if (inizio < 0) return testo[..3000] + "\n[...]\n" + testo[^3000..];

        var titolo = testo[..Math.Min(inizio, 700)];
        var dispositivo = testo[inizio..];
        if (dispositivo.Length > 5000)
            dispositivo = dispositivo[..3000] + "\n[... altre confezioni con la stessa classificazione ...]\n" + dispositivo[^1800..];
        return titolo + "\n[... premesse omesse ...]\n" + dispositivo;
    }

    /// <summary>Riempie con le regole ciò che l'AI non ha trovato (o tutto, se l'AI non risponde).</summary>
    private static Lettura Completa(Lettura? ai, string testo)
    {
        string Scegli(string? daAi, Regex rx)
        {
            if (!string.IsNullOrWhiteSpace(daAi) && !daAi.Contains(NonIndicato, StringComparison.OrdinalIgnoreCase)) return daAi.Trim();
            var m = rx.Match(testo);
            return m.Success ? m.Groups[1].Value.Trim().TrimEnd('.', ';', ',', ':') : NonIndicato;
        }

        var criteri = ai?.Criteri?.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).ToList() ?? [];
        if (criteri.Count == 0 && RxCriteri().Match(testo) is { Success: true } mc)
            criteri = [.. mc.Groups[1].Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(c => c.TrimEnd('.'))];

        // Classe e regime di fornitura hanno una forma fissa nella determina: lì la regola è più affidabile dell'AI.
        string Fissa(Regex rx, string? daAi, Regex riserva) =>
            rx.Match(testo) is { Success: true } m ? RxSpazi().Replace(m.Groups[1].Value, " ").Trim() : Scegli(daAi, riserva);

        var chi = RxSigla().Replace(Scegli(ai?.ChiPrescrive, RxChi()), "").Trim();
        var semplice = ai?.InParoleSemplici;
        if (string.IsNullOrWhiteSpace(semplice))
            semplice = $"Questo farmaco è rimborsato dal Servizio sanitario solo per alcune persone, con criteri precisi. " +
                       $"Può prescriverlo: {chi}. Per sapere se può riguardarti, parlane con il tuo medico.";

        return new Lettura(
            Scegli(ai?.Farmaco, RxFarmaco()), Scegli(ai?.PrincipioAttivo, RxPrincipio()),
            Scegli(ai?.Indicazione, RxIndicazione()), Fissa(RxClasseFissa(), ai?.ClasseRimborso, RxClasse()),
            Fissa(RxRegimeFisso(), ai?.RegimeFornitura, RxRegime()), chi, criteri, RxNumeri().Replace(semplice, "").Trim());
    }

    private static string ScriviBozza(Lettura l, bool registro, bool piano, string? durata, bool innovativo, string? nota, bool pht)
    {
        static string SiNo(bool v) => v ? "sì" : "no";
        var sb = new StringBuilder();
        sb.AppendLine("BOZZA · SCHEDA PER LA COMMISSIONE DEL PRONTUARIO REGIONALE");
        sb.AppendLine("Preparata in automatico da Cursus Access: da verificare e firmare a cura dell'ufficio.");
        sb.AppendLine();
        sb.AppendLine($"Medicinale: {l.Farmaco} ({l.PrincipioAttivo})");
        sb.AppendLine($"Indicazione rimborsata: {l.Indicazione}");
        sb.AppendLine($"Classe di rimborsabilità: {l.ClasseRimborso}");
        sb.AppendLine($"Regime di fornitura: {l.RegimeFornitura}");
        sb.AppendLine($"Prescrittori: {l.ChiPrescrive}");
        sb.AppendLine($"Nota AIFA: {nota ?? "nessuna"}");
        sb.AppendLine($"PHT (prontuario della distribuzione diretta): {SiNo(pht)}");
        sb.AppendLine($"Registro di monitoraggio AIFA: {SiNo(registro)}");
        sb.AppendLine($"Piano terapeutico: {SiNo(piano)}{(piano && durata is not null ? $" ({durata})" : "")}");
        sb.AppendLine($"Innovatività: {SiNo(innovativo)}");
        if (l.Criteri.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Criteri di eleggibilità:");
            foreach (var c in l.Criteri) sb.AppendLine($"- {c}");
        }
        sb.AppendLine();
        sb.AppendLine("Proposta: " + (innovativo
            ? "disponibilità immediata e contestuale aggiornamento del prontuario."
            : "inserimento nel prontuario regionale alla prima seduta utile."));
        return sb.ToString();
    }
}
