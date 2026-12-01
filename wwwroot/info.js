// Trasforma ogni riquadro "A cosa serve" in una "i" accanto al titolo che lo precede: un clic apre il popup con la descrizione.
// I riquadri senza un titolo prima di loro restano come sono.
(() => {
  let aperto = null;
  const chiudi = () => {
    if (!aperto) return;
    aperto.popup.hidden = true;
    aperto.bottone.setAttribute('aria-expanded', 'false');
    aperto = null;
  };

  document.querySelectorAll('.acosa').forEach((riquadro, indice) => {
    const etichetta = riquadro.querySelector('b');
    if (!etichetta || etichetta.textContent.trim() !== 'A cosa serve') return;
    let titolo = riquadro.previousElementSibling;
    while (titolo && !/^H[1-4]$/.test(titolo.tagName)) titolo = titolo.previousElementSibling;
    if (!titolo) return;

    etichetta.remove();
    const descrizione = riquadro.textContent.replace(/\s+/g, ' ').trim();

    const bottone = document.createElement('button');
    bottone.type = 'button';
    bottone.className = 'info-bottone';
    bottone.textContent = 'i';
    bottone.setAttribute('aria-label', 'A cosa serve: ' + titolo.textContent.replace(/\s+/g, ' ').trim());
    bottone.setAttribute('aria-expanded', 'false');
    bottone.setAttribute('aria-controls', 'info-' + indice);

    const popup = document.createElement('div');
    popup.className = 'info-popup';
    popup.id = 'info-' + indice;
    popup.setAttribute('role', 'note');
    popup.hidden = true;
    const capo = document.createElement('strong');
    capo.textContent = 'A cosa serve';
    const testo = document.createElement('p');
    testo.textContent = descrizione;
    popup.append(capo, testo);

    titolo.classList.add('con-info');
    titolo.append(' ', bottone, popup);
    riquadro.remove();

    bottone.addEventListener('click', evento => {
      evento.stopPropagation();
      const eraAperto = aperto && aperto.popup === popup;
      chiudi();
      if (eraAperto) return;
      popup.hidden = false;
      bottone.setAttribute('aria-expanded', 'true');
      aperto = { popup, bottone };
    });
    popup.addEventListener('click', evento => evento.stopPropagation());
  });

  // Con #info nell'indirizzo si apre il primo popup visibile: utile per mostrare la funzione senza cliccare.
  if (location.hash === '#info')
    setTimeout(() => [...document.querySelectorAll('.info-bottone')].find(b => b.offsetParent !== null)?.click(), 1200);

  document.addEventListener('click', chiudi);
  document.addEventListener('keydown', evento => {
    if (evento.key !== 'Escape' || !aperto) return;
    const bottone = aperto.bottone;
    chiudi();
    bottone.focus();
  });
})();
