(() => {
  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
  const root = document.documentElement;
  const styles = getComputedStyle(root);
  const registered = new WeakSet();
  const runningDetails = new WeakMap();
  let revealObserver;

  const tokens = {
    instant: Number.parseFloat(styles.getPropertyValue('--motion-duration-instant')),
    fast: Number.parseFloat(styles.getPropertyValue('--motion-duration-fast')),
    normal: Number.parseFloat(styles.getPropertyValue('--motion-duration-normal')),
    enter: styles.getPropertyValue('--motion-ease-enter').trim(),
    morph: styles.getPropertyValue('--motion-ease-morph').trim(),
    state: styles.getPropertyValue('--motion-ease-state').trim(),
    stateDistance: styles.getPropertyValue('--motion-distance-state').trim(),
    detailDistance: styles.getPropertyValue('--motion-distance-detail').trim()
  };

  function reveal(element) {
    element.classList.add('is-visible');
    revealObserver?.unobserve(element);
  }

  function registerReveal(element) {
    if (registered.has(element)) return;
    registered.add(element);

    if (reducedMotion.matches || !revealObserver) {
      reveal(element);
      return;
    }

    revealObserver.observe(element);
  }

  function registerTree(container) {
    if (container instanceof Element && container.matches('[data-reveal]')) {
      registerReveal(container);
    }

    container.querySelectorAll?.('[data-reveal]').forEach(registerReveal);
  }

  function animateState(element) {
    if (reducedMotion.matches || element.hidden) return;

    element.animate(
      [
        { opacity: 0, transform: `translate3d(0, ${tokens.stateDistance}, 0)` },
        { opacity: 1, transform: 'translate3d(0, 0, 0)' }
      ],
      {
        duration: tokens.normal,
        easing: tokens.enter,
        fill: 'both'
      }
    );
  }

  function setDetailsState(details, targetOpen) {
    const current = runningDetails.get(details);
    const answer = details.querySelector('p');
    const startHeight = details.getBoundingClientRect().height;
    const answerStyle = current && answer ? getComputedStyle(answer) : null;
    const startOpacity = answerStyle?.opacity ?? (targetOpen ? '0' : '1');
    const startTransform = answerStyle?.transform === 'none'
      ? 'translate3d(0, 0, 0)'
      : answerStyle?.transform ?? (targetOpen
        ? `translate3d(0, -${tokens.detailDistance}, 0)`
        : 'translate3d(0, 0, 0)');

    current?.animation.cancel();
    current?.answerAnimation?.cancel();

    details.open = true;
    details.style.height = 'auto';
    const fullHeight = details.getBoundingClientRect().height;
    details.open = false;
    const collapsedHeight = details.getBoundingClientRect().height;
    details.open = true;
    const endHeight = targetOpen ? fullHeight : collapsedHeight;

    if (reducedMotion.matches || !answer) {
      details.open = targetOpen;
      details.style.removeProperty('height');
      details.style.removeProperty('overflow');
      runningDetails.delete(details);
      return;
    }

    details.style.height = `${startHeight}px`;
    details.style.overflow = 'hidden';

    const animation = details.animate(
      [{ height: `${startHeight}px` }, { height: `${endHeight}px` }],
      { duration: tokens.normal, easing: tokens.state }
    );
    const answerAnimation = answer.animate(
      [
        { opacity: startOpacity, transform: startTransform },
        {
          opacity: targetOpen ? 1 : 0,
          transform: targetOpen
            ? 'translate3d(0, 0, 0)'
            : `translate3d(0, -${tokens.detailDistance}, 0)`
        }
      ],
      { duration: tokens.normal, easing: tokens.state, fill: 'both' }
    );
    const state = { animation, answerAnimation, targetOpen };

    runningDetails.set(details, state);
    animation.onfinish = () => {
      if (runningDetails.get(details) !== state) return;
      details.open = targetOpen;
      details.style.removeProperty('height');
      details.style.removeProperty('overflow');
      answerAnimation.cancel();
      runningDetails.delete(details);
    };
  }

  function createEditorialFaq() {
    const hybrid = document.querySelector('[data-faq-hybrid]');
    const source = hybrid?.querySelector('[data-faq-mobile]');
    const editorial = hybrid?.querySelector('[data-faq-editorial]');
    if (!hybrid || !source || !editorial) return;

    const entries = [...source.querySelectorAll('details')].map((details) => ({
      question: details.querySelector('summary')?.textContent.trim(),
      answer: details.querySelector('p')?.textContent.trim()
    })).filter(({ question, answer }) => question && answer);
    if (!entries.length) return;

    const questionList = document.createElement('div');
    const panel = document.createElement('article');
    const stage = document.createElement('div');

    questionList.className = 'faq-question-list';
    questionList.setAttribute('role', 'tablist');
    questionList.setAttribute('aria-label', 'Perguntas frequentes');
    questionList.setAttribute('aria-orientation', 'vertical');
    panel.className = 'faq-answer-panel';
    panel.id = 'faq-editorial-answer';
    panel.tabIndex = 0;
    panel.setAttribute('role', 'tabpanel');
    stage.className = 'faq-answer-stage';
    panel.append(stage);

    let selectedIndex = -1;
    let activeContent;
    let panelAnimations = [];

    function createAnswerContent(entry) {
      const content = document.createElement('div');
      const kicker = document.createElement('p');
      const title = document.createElement('h3');
      const answer = document.createElement('p');
      const note = document.createElement('small');

      content.className = 'faq-answer-content';
      kicker.className = 'faq-answer-kicker';
      kicker.textContent = 'Resposta demonstrativa';
      title.textContent = entry.question;
      answer.textContent = entry.answer;
      note.textContent = 'Conteúdo provisório · nenhuma informação será publicada sem autorização.';
      content.append(kicker, title, answer, note);
      return content;
    }

    function select(button, { moveFocus = false, animate = true } = {}) {
      const index = Number(button.dataset.faqIndex);
      if (!Number.isInteger(index) || index === selectedIndex) {
        if (moveFocus) button.focus();
        return;
      }

      const outgoing = activeContent;
      const outgoingStyle = outgoing && panelAnimations.length ? getComputedStyle(outgoing) : null;
      const startOpacity = outgoingStyle?.opacity ?? '1';
      const startTransform = outgoingStyle?.transform === 'none'
        ? 'translate3d(0, 0, 0)'
        : outgoingStyle?.transform ?? 'translate3d(0, 0, 0)';
      panelAnimations.forEach((animation) => animation.cancel());
      panelAnimations = [];
      [...stage.children].forEach((child) => {
        if (child !== outgoing) child.remove();
      });

      questionList.querySelectorAll('[role="tab"]').forEach((item) => {
        const selected = item === button;
        item.setAttribute('aria-selected', String(selected));
        item.tabIndex = selected ? 0 : -1;
      });
      panel.setAttribute('aria-labelledby', button.id);
      selectedIndex = index;
      if (moveFocus) button.focus();

      const incoming = createAnswerContent(entries[index]);
      outgoing?.removeAttribute('data-active');
      incoming.setAttribute('data-active', '');
      stage.append(incoming);
      activeContent = incoming;

      if (!animate || !outgoing) {
        stage.replaceChildren(incoming);
        return;
      }

      const outgoingFrames = reducedMotion.matches
        ? [{ opacity: startOpacity }, { opacity: 0 }]
        : [
            { opacity: startOpacity, transform: startTransform },
            { opacity: 0, transform: `translate3d(0, -${tokens.detailDistance}, 0)` }
          ];
      const incomingFrames = reducedMotion.matches
        ? [{ opacity: 0 }, { opacity: 1 }]
        : [
            { opacity: 0, transform: `translate3d(0, ${tokens.detailDistance}, 0)` },
            { opacity: 1, transform: 'translate3d(0, 0, 0)' }
          ];
      const options = {
        duration: reducedMotion.matches ? tokens.instant : tokens.normal,
        easing: reducedMotion.matches ? tokens.state : tokens.morph,
        fill: 'both'
      };
      const outgoingAnimation = outgoing.animate(outgoingFrames, options);
      const incomingAnimation = incoming.animate(incomingFrames, options);
      panelAnimations = [outgoingAnimation, incomingAnimation];
      incomingAnimation.onfinish = () => {
        if (activeContent !== incoming) return;
        outgoingAnimation.cancel();
        incomingAnimation.cancel();
        stage.replaceChildren(incoming);
        panelAnimations = [];
      };
    }

    entries.forEach((entry, index) => {
      const button = document.createElement('button');
      const number = document.createElement('span');
      const label = document.createElement('span');

      button.type = 'button';
      button.id = `faq-question-${index}`;
      button.dataset.faqIndex = String(index);
      button.setAttribute('role', 'tab');
      button.setAttribute('aria-controls', panel.id);
      button.setAttribute('aria-selected', 'false');
      button.tabIndex = -1;
      number.textContent = String(index + 1).padStart(2, '0');
      label.textContent = entry.question;
      button.append(number, label);
      button.addEventListener('click', (event) => select(button, { animate: event.detail !== 0 }));
      questionList.append(button);
    });

    questionList.addEventListener('keydown', (event) => {
      if (!['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) return;
      const buttons = [...questionList.querySelectorAll('[role="tab"]')];
      const currentIndex = buttons.indexOf(event.target.closest('[role="tab"]'));
      if (currentIndex < 0) return;
      const targetIndex = event.key === 'Home'
        ? 0
        : event.key === 'End'
          ? buttons.length - 1
          : (currentIndex + (event.key === 'ArrowDown' ? 1 : -1) + buttons.length) % buttons.length;

      event.preventDefault();
      select(buttons[targetIndex], { moveFocus: true, animate: false });
    });

    editorial.replaceChildren(questionList, panel);
    editorial.hidden = false;
    hybrid.classList.add('is-enhanced');
    select(questionList.querySelector('[role="tab"]'), { animate: false });
  }

  if (reducedMotion.matches || !('IntersectionObserver' in window)) {
    root.classList.add('motion-reduced');
  } else {
    root.classList.add('motion-ready');
    revealObserver = new IntersectionObserver(
      (entries) => entries.forEach((entry) => {
        if (entry.isIntersecting) reveal(entry.target);
      }),
      { threshold: 0.12, rootMargin: '0px 0px -8% 0px' }
    );
  }

  registerTree(document);
  createEditorialFaq();

  const mutations = new MutationObserver((entries) => {
    entries.forEach((entry) => {
      if (entry.type === 'childList') {
        entry.addedNodes.forEach((node) => {
          if (node instanceof Element) registerTree(node);
        });
      }

      if (entry.type === 'attributes' && entry.target.matches('[data-motion-state]')) {
        animateState(entry.target);
      }
    });
  });

  mutations.observe(document.body, {
    attributes: true,
    attributeFilter: ['hidden'],
    childList: true,
    subtree: true
  });

  document.addEventListener('click', (event) => {
    const summary = event.target.closest?.('[data-faq-mobile] summary');
    if (!summary) return;

    event.preventDefault();
    const details = summary.parentElement;
    const current = runningDetails.get(details);
    const targetOpen = !(current?.targetOpen ?? details.open);
    setDetailsState(details, targetOpen);
  });

  reducedMotion.addEventListener('change', (event) => {
    if (!event.matches) return;

    root.classList.remove('motion-ready');
    root.classList.add('motion-reduced');
    document.querySelectorAll('[data-reveal]').forEach(reveal);
    document.querySelectorAll('[data-faq-mobile] details').forEach((details) => {
      const current = runningDetails.get(details);
      if (!current) return;
      current.animation.cancel();
      current.answerAnimation?.cancel();
      details.open = current.targetOpen;
      details.style.removeProperty('height');
      details.style.removeProperty('overflow');
      runningDetails.delete(details);
    });
    document.querySelectorAll('.faq-answer-panel').forEach((panel) => {
      panel.getAnimations().forEach((animation) => animation.cancel());
      const stage = panel.querySelector('.faq-answer-stage');
      const active = stage?.querySelector('[data-active]');
      if (stage && active) stage.replaceChildren(active);
    });
  });
})();
