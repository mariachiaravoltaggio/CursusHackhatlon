// Presentazione di Cursus: una diapositiva alla volta, frecce o PagSu/PagGiù per spostarsi, Esc per uscire.
// La diapositiva aperta resta nell'indirizzo (#3), così si può ricaricare o condividere.
(() => {
  const $ = id => document.getElementById(id);
  const crea = (tag, classe, testo) => {
    const e = document.createElement(tag);
    if (classe) e.className = classe;
    if (testo !== undefined) e.textContent = testo;
    return e;
  };
  const fermo = matchMedia('(prefers-reduced-motion: reduce)').matches;

  // ---------- Navigazione ----------
  const diapositive = [...document.querySelectorAll('.diapositiva')];
  let indice = 0;
  const pallini = $('pallini');
  diapositive.forEach((d, i) => {
    const li = crea('li');
    const b = crea('button');
    b.type = 'button';
    b.setAttribute('aria-label', `${i + 1}. ${d.dataset.titolo}`);
    b.addEventListener('click', () => vai(i));
    li.append(b);
    pallini.append(li);
  });

  // Uscendo si torna alla pagina da cui si è arrivati, se era Cursus.
  const provenienza = document.referrer && new URL(document.referrer).origin === location.origin && !document.referrer.includes('/presentazione/')
    ? document.referrer : '/access/';
  $('esci').href = provenienza;

  function vai(nuovo) {
    nuovo = Math.max(0, Math.min(diapositive.length - 1, nuovo));
    const vecchio = diapositive[indice];
    if (nuovo !== indice) {
      vecchio.classList.remove('attiva');
      vecchio.classList.toggle('uscita', nuovo > indice);
    }
    indice = nuovo;
    const d = diapositive[indice];
    d.classList.remove('uscita');
    d.classList.add('attiva');
    diapositive.forEach((x, i) => { x.setAttribute('aria-hidden', i !== indice); x.inert = i !== indice; });
    [...pallini.querySelectorAll('button')].forEach((b, i) => { if (i === indice) b.setAttribute('aria-current', 'step'); else b.removeAttribute('aria-current'); });
    $('contatore').textContent = `${indice + 1} / ${diapositive.length}`;
    $('indietro').disabled = indice === 0;
    $('avanti').disabled = indice === diapositive.length - 1;
    document.title = indice === 0 ? 'Cursus · Presentazione' : `Cursus · ${d.dataset.titolo}`;
    history.replaceState(null, '', '#' + (indice + 1));
    window.scrollTo({ top: 0 });
    entra(d);
  }
  $('avanti').addEventListener('click', () => vai(indice + 1));
  $('indietro').addEventListener('click', () => vai(indice - 1));
  document.querySelectorAll('[data-vai="avanti"]').forEach(b => b.addEventListener('click', () => vai(indice + 1)));
  document.addEventListener('keydown', e => {
    if (['INPUT', 'TEXTAREA', 'SELECT'].includes(e.target.tagName)) return;
    if (['ArrowRight', 'PageDown'].includes(e.key)) { e.preventDefault(); vai(indice + 1); }
    else if (['ArrowLeft', 'PageUp'].includes(e.key)) { e.preventDefault(); vai(indice - 1); }
    else if (e.key === 'Escape') location.href = provenienza;
  });

  // Animazioni che ripartono ogni volta che si entra in una diapositiva.
  const timer = [];
  function entra(d) {
    while (timer.length) clearTimeout(timer.pop());
    d.querySelectorAll('.numero-vivo').forEach(conta);
    if (d.contains($('corsaRegioni'))) corsaRegioni();
    if (d.contains($('corsie'))) corsie();
    if (d.contains($('semafori'))) semafori();
    if (d.contains($('staffetta'))) staffetta(0);
  }
  const dopo = (ms, f) => timer.push(setTimeout(f, fermo ? 0 : ms));

  function conta(el) {
    const fino = Number(el.dataset.fino);
    if (fermo) { el.textContent = fino; return; }
    const inizio = performance.now(), durata = 1400;
    const passo = t => {
      const p = Math.min(1, (t - inizio) / durata);
      el.textContent = Math.round(fino * (1 - Math.pow(1 - p, 3)));
      if (p < 1) requestAnimationFrame(passo);
    };
    requestAnimationFrame(passo);
  }

  // ---------- 2 · La staffetta ----------
  const ENTI = [
    { icona: '🌍', nome: 'Europa', doc: 'autorizzazione', oggi: "EMA dà il parere, la Commissione europea autorizza il farmaco per tutta l'Unione.",
      cursus: 'Cursus registra la tappa, con la fonte, nella timeline della cura.' },
    { icona: '🏭', nome: 'Azienda', doc: 'domanda di rimborso', oggi: "L'azienda decide quando chiedere ad AIFA prezzo e rimborso. Nel caso reale sono passati 656 giorni.",
      cursus: 'Non dipende dagli enti pubblici: Cursus lo rende visibile, non lo accorcia.' },
    { icona: '⚖️', nome: 'AIFA', doc: 'esito del CdA, poi determina', oggi: 'Commissione scientifica ed economica, consiglio di amministrazione, determina. La decisione si conosce settimane prima della Gazzetta.',
      cursus: "Dal giorno dell'esito del consiglio di amministrazione Cursus prepara il pacchetto anticipato per ogni Regione." },
    { icona: '📰', nome: 'Gazzetta', doc: 'avviso', oggi: "Dal 2025 in Gazzetta esce solo l'avviso; la determina è sul portale TrovaNormeFarmaco. Il rimborso vale dal giorno dopo.",
      cursus: "Cursus legge ogni giorno la Gazzetta e riconosce l'avviso della cura che la Regione sta aspettando." },
    { icona: '🏛️', nome: 'Regione', doc: 'scheda, nota, prontuario', oggi: 'Ogni Regione legge la determina, scrive la scheda per la commissione del prontuario, firma una nota per ospedali e farmacie.',
      cursus: 'Le carte sono già pronte: scheda, nota con i dati dell\'ente, passi da fare. Restano solo le decisioni.' },
    { icona: '🏥', nome: 'Ospedali e ASL', doc: 'centri, piano, acquisto', oggi: "Le aziende sanitarie aspettano la nota regionale per sapere chi prescrive e come arriva il farmaco.",
      cursus: 'La nota arriva prima, con le regole già scritte nella forma che conoscono.' },
    { icona: '🧑', nome: 'Paziente', doc: 'spiegazione chiara', oggi: 'Il paziente non sa a che punto è la sua cura, né cosa portare alla visita.',
      cursus: 'Vede la timeline della sua cura e la spiegazione in parole semplici pubblicata dalla sua Regione.' }
  ];
  const lista = $('staffetta');
  const testimone = crea('span', 'testimone');
  lista.append(testimone);
  ENTI.forEach((e, i) => {
    const li = crea('li');
    const b = crea('button');
    b.type = 'button';
    b.setAttribute('aria-pressed', 'false');
    b.append(crea('span', 'tondo', e.icona), crea('span', '', e.nome), crea('span', 'doc', e.doc));
    b.addEventListener('click', () => staffetta(i, true));
    li.append(b);
    lista.append(li);
  });
  let giroStaffetta = null;
  function staffetta(i, fermaGiro) {
    if (fermaGiro) { clearInterval(giroStaffetta); giroStaffetta = null; }
    const bottoni = [...lista.querySelectorAll('button')];
    bottoni.forEach((b, j) => b.setAttribute('aria-pressed', j === i));
    testimone.style.left = `calc(${(i + .5) / ENTI.length * 100}% - 8px)`;
    const e = ENTI[i], box = $('dettaglioStaffetta');
    box.textContent = '';
    box.append(crea('h3', '', `${e.icona} ${e.nome}`), crea('p', '', 'Oggi: ' + e.oggi), crea('p', 'con-cursus', 'Con Cursus: ' + e.cursus));
    if (!fermaGiro && !giroStaffetta && !fermo)
      giroStaffetta = setInterval(() => {
        if (!lista.closest('.diapositiva').classList.contains('attiva')) { clearInterval(giroStaffetta); giroStaffetta = null; return; }
        const attuale = bottoni.findIndex(b => b.getAttribute('aria-pressed') === 'true');
        staffetta((attuale + 1) % ENTI.length);
      }, 3200);
  }

  // ---------- 4 · Corsa delle Regioni (dati del caso reale, presi dall'app) ----------
  let regioni = [];
  fetch('/api/access/caso-reale').then(r => r.ok ? r.json() : null).then(c => {
    if (!c) return;
    const primi = {};
    for (const r of c.regioni) if (!(r.regione in primi) || r.giorniDallaGazzetta < primi[r.regione]) primi[r.regione] = r.giorniDallaGazzetta;
    regioni = Object.entries(primi).sort((a, b) => a[1] - b[1]);
    if (diapositive[indice].contains($('corsaRegioni'))) corsaRegioni();
  }).catch(() => {});
  function corsaRegioni() {
    const box = $('corsaRegioni');
    box.textContent = '';
    const massimo = Math.max(...regioni.map(r => r[1]), 1);
    regioni.forEach(([nome, giorni], i) => {
      const riga = crea('div', 'riga' + (i === 0 ? ' prima' : ''));
      const pista = crea('div', 'pista'), riempi = crea('div', 'riempi');
      pista.append(riempi);
      const valore = crea('span', 'valore', `${giorni} g`);
      riga.append(crea('span', 'nome', nome), pista, valore);
      box.append(riga);
      dopo(150 + i * 140, () => { riempi.style.width = (giorni / massimo * 100) + '%'; });
    });
  }

  // ---------- 6 · Oggi / Con Cursus ----------
  const CONFRONTO = [
    ['Quando si parte', 'Il giorno della Gazzetta', 'La Regione scopre la cura quando il rimborso è già attivo.',
      "Dall'esito di AIFA", 'Nel caso reale, 24 giorni prima della Gazzetta: le carte nascono dalla decisione.'],
    ['Avviso in Gazzetta', 'Si cerca a mano', "L'avviso AIFA elenca decine di determine con il solo nome commerciale.",
      'Lo trova Cursus', 'Ogni giorno legge i numeri della Gazzetta e riconosce la cura attesa.'],
    ['Scheda per il prontuario', 'Riscritta da un funzionario', 'Si ricopiano a mano indicazione, classe, regime, prescrittori.',
      'Già compilata', 'Dalla determina, con classe e regime letti da regole fisse, da verificare e firmare.'],
    ['Nota della Regione', 'Da zero, 21 volte', 'Ogni Regione scrive la sua, in fretta: la prima del caso reale aveva due errori.',
      'Schema comune o riuso', "La bozza nasce dallo schema o dall'atto della Regione più veloce, con i dati dell'ente."],
    ['Tra Regioni', 'Ognuna per conto suo', 'Gli atti sono sparsi sui siti regionali, in formati diversi.',
      'Un registro condiviso', 'Chi ha fatto cosa e quando, con il link: i passi già coperti risultano spuntati.'],
    ['Il paziente', 'Non sa a che punto è', 'Le carte sono scritte per gli uffici, e cambiano da Regione a Regione.',
      'Vede la sua cura', 'La timeline, la spiegazione in parole semplici della sua Regione, gli studi clinici aperti.']
  ];
  const confronto = $('confronto');
  for (const [chi, oggiT, oggiS, cursusT, cursusS] of CONFRONTO) {
    const li = crea('li'), gira = crea('div', 'gira');
    const fronte = crea('div', 'faccia'), retro = crea('div', 'faccia retro');
    fronte.append(crea('span', 'chi', chi), crea('b', '', oggiT), crea('span', 'testo', oggiS));
    retro.append(crea('span', 'chi', chi), crea('b', '', cursusT), crea('span', 'testo', cursusS));
    gira.append(fronte, retro);
    li.append(gira);
    confronto.append(li);
  }
  document.querySelectorAll('.interruttore button').forEach(b => b.addEventListener('click', () => {
    document.querySelectorAll('.interruttore button').forEach(x => x.setAttribute('aria-pressed', x === b));
    confronto.classList.toggle('cursus', b.dataset.modo === 'cursus');
  }));

  // ---------- 7 · Il giorno zero: due corsie ----------
  const PASSI_OGGI = ["Giorno 0: esce la Gazzetta, la Regione lo scopre", 'Si legge la determina', 'Si scrive la scheda per la commissione',
    'Si scrive la nota da zero', 'Giorno 66: nota firmata (Lazio, caso reale)'];
  const PASSI_CURSUS = ["Prima della Gazzetta: pacchetto anticipato dall'esito di AIFA", "Giorno 0: Cursus trova l'avviso", 'Si confermano i dati sulla determina',
    'Si prendono le decisioni lasciate vuote', 'Giorno 3: nota firmata (il tempo reale della Regione più veloce)'];
  function corsie() {
    const elenco = $('passiCorsia');
    elenco.textContent = '';
    const voci = [];
    elenco.append(crea('li', 'titolo-passi', 'Oggi'), crea('li', 'titolo-passi', 'Con Cursus'));
    for (let i = 0; i < PASSI_OGGI.length; i++) {
      const a = crea('li', '', PASSI_OGGI[i]), b = crea('li', 'cursus', PASSI_CURSUS[i]);
      elenco.append(a, b);
      voci.push([a, b]);
    }
    const piste = [...document.querySelectorAll('.corsia')];
    const fine = { oggi: 66, cursus: 3 };
    for (const c of piste) {
      const nome = c.dataset.corsia, segnale = c.querySelector('.segnale'), numero = c.querySelector('.giorni-corsia b');
      segnale.style.transition = 'none';
      segnale.style.width = '0';
      numero.textContent = '0';
      void segnale.offsetWidth;
      const durata = nome === 'oggi' ? 6000 : 1500;
      segnale.style.transition = fermo ? 'none' : `width ${durata}ms linear`;
      dopo(300, () => { segnale.style.width = (fine[nome] / 66 * 100) + '%'; });
      if (fermo) { numero.textContent = fine[nome]; continue; }
      const inizio = performance.now() + 300;
      const passo = t => {
        const p = Math.max(0, Math.min(1, (t - inizio) / durata));
        numero.textContent = Math.round(fine[nome] * p);
        if (p < 1 && c.closest('.diapositiva').classList.contains('attiva')) requestAnimationFrame(passo);
      };
      requestAnimationFrame(passo);
    }
    voci.forEach(([a, b], i) => {
      dopo(300 + i * 1500, () => a.classList.add('fatto'));
      dopo(300 + i * 375, () => b.classList.add('fatto'));
    });
  }
  $('riparti').addEventListener('click', corsie);

  // ---------- 9 · Semafori di Verify ----------
  const SITI = [
    ['verde', '✓', 'farmacia-del-corso.example', "Nell'elenco delle farmacie autorizzate, logo valido, solo prodotti da banco."],
    ['giallo', '!', 'farmacia-sole.example', "Nell'elenco, ma senza il logo comune: meglio chiedere prima."],
    ['rosso', '✕', 'farmaci-rapidi-shop.example', 'Non è nell\'elenco, il logo porta a un\'altra farmacia, vende GLP-1 senza ricetta.']
  ];
  const boxSemafori = $('semafori');
  for (const [colore, segno, sito, testo] of SITI) {
    const s = crea('div', 'semaforo-pres ' + colore);
    const parole = crea('span');
    parole.append(crea('b', '', sito), testo);
    s.append(crea('span', 'luce', segno), parole);
    boxSemafori.append(s);
  }
  function semafori() {
    const tutti = [...boxSemafori.children];
    tutti.forEach(s => s.classList.remove('acceso'));
    tutti.forEach((s, i) => dopo(400 + i * 900, () => { tutti.forEach(x => x.classList.remove('acceso')); s.classList.add('acceso'); }));
    dopo(400 + tutti.length * 900, () => tutti.forEach(s => s.classList.add('acceso')));
  }

  // ---------- 11 · La visione: quanto si recupera togliendo tempo documentale ----------
  // Tempi reali del caso tirzepatide. "documentale" = tempo in cui la decisione è presa e si aspettano le carte.
  const FASI = [
    { chi: "L'azienda chiede il rimborso", nota: 'decisione · resta', giorni: 656, documentale: false },
    { chi: 'AIFA valuta e negozia', nota: 'decisione · resta', giorni: 211, documentale: false },
    { chi: 'AIFA scrive la determina', nota: 'carte · dalla delibera alla determina', giorni: 15, documentale: true, ambito: 'visione' },
    { chi: 'La Gazzetta la pubblica', nota: 'carte · dalla determina alla pubblicazione', giorni: 9, documentale: true, ambito: 'visione' },
    { chi: 'Le Regioni scrivono il loro atto', nota: 'carte · dalla Gazzetta al primo atto, in media', giorni: 50, documentale: true, ambito: 'cursus' }
  ];
  const visione = $('visione');
  const massimoFasi = Math.max(...FASI.map(f => f.giorni));
  const righe = FASI.map(f => {
    const li = crea('li', f.documentale ? 'documentale' : 'fisso');
    const chi = crea('span', 'chi', f.chi);
    if (f.ambito) chi.append(' ', crea('span', f.ambito === 'cursus' ? 'ambito oggi-cursus' : 'ambito ipotesi', f.ambito === 'cursus' ? 'Cursus, oggi' : 'Visione'));
    chi.append(crea('small', '', f.nota));
    const pista = crea('div', 'pista'), riempi = crea('div', 'riempi');
    // Per le carte resta visibile, in trasparenza, la lunghezza di oggi.
    if (f.documentale) { const oggi = crea('div', 'oggi'); oggi.style.width = Math.max(.6, f.giorni / massimoFasi * 100) + '%'; pista.append(oggi); }
    pista.append(riempi);
    const giorni = crea('span', 'giorni');
    li.append(chi, pista, giorni);
    visione.append(li);
    return { f, riempi, giorni };
  });
  function aggiornaVisione() {
    const r = Number($('riduzione').value) / 100;
    $('percentuale').textContent = Math.round(r * 100) + '%';
    let totale = 0, prima = 0, conCursus = 0;
    for (const { f, riempi, giorni } of righe) {
      const g = f.documentale ? Math.round(f.giorni * (1 - r)) : f.giorni;
      totale += g; prima += f.giorni;
      if (f.ambito === 'cursus') conCursus += f.giorni - g;
      riempi.style.width = Math.max(.6, g / massimoFasi * 100) + '%';
      giorni.textContent = f.documentale && g !== f.giorni ? `${f.giorni} → ${g} g` : g + ' g';
    }
    const box = $('totaleVisione');
    box.textContent = '';
    if (prima === totale) box.append('Oggi: ', crea('b', '', `${prima} giorni`), ' dalla prima autorizzazione al primo atto regionale (in media).');
    else {
      // Due numeri distinti: ciò che fa Cursus oggi (le Regioni) e ciò che arriva se lo stesso metodo lo adottano anche AIFA e Gazzetta.
      const riga1 = crea('span', 'riga-totale');
      riga1.append('Con Cursus nelle Regioni: ', crea('b', '', `${conCursus} giorni prima`), ' per ogni paziente.');
      const riga2 = crea('span', 'riga-totale ipotesi');
      riga2.append('Se lo stesso metodo arriva anche ad AIFA e Gazzetta: ', crea('b', '', `${prima - totale} giorni`), ', senza toccare una sola decisione.');
      box.append(riga1, riga2);
    }
  }
  $('riduzione').addEventListener('input', aggiornaVisione);
  aggiornaVisione();

  // ---------- Avvio ----------
  const daIndirizzo = () => { const n = parseInt(location.hash.slice(1), 10); return Number.isFinite(n) ? n - 1 : 0; };
  addEventListener('hashchange', () => { if (daIndirizzo() !== indice) vai(daIndirizzo()); });
  vai(daIndirizzo());
})();
