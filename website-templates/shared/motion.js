(() => {
  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
  const root = document.documentElement;
  const styles = getComputedStyle(root);
  const registered = new WeakSet();
  let revealObserver;

  const tokens = {
    fast: Number.parseFloat(styles.getPropertyValue('--motion-duration-fast')),
    normal: Number.parseFloat(styles.getPropertyValue('--motion-duration-normal')),
    enter: styles.getPropertyValue('--motion-ease-enter').trim(),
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

  document.addEventListener('toggle', (event) => {
    const details = event.target;
    if (!(details instanceof HTMLDetailsElement) || !details.open || reducedMotion.matches) return;

    details.querySelector('p')?.animate(
      [
        { opacity: 0, transform: `translate3d(0, -${tokens.detailDistance}, 0)` },
        { opacity: 1, transform: 'translate3d(0, 0, 0)' }
      ],
      { duration: tokens.fast, easing: tokens.state }
    );
  }, true);

  reducedMotion.addEventListener('change', (event) => {
    if (!event.matches) return;

    root.classList.remove('motion-ready');
    root.classList.add('motion-reduced');
    document.querySelectorAll('[data-reveal]').forEach(reveal);
  });
})();
