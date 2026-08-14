import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

const previewPath = '/preview/preview-quality-test-token';
const faqQuestions = [
  'Quais serviços podem ser apresentados neste site?',
  'Como o cliente poderá solicitar atendimento?',
  'Quais informações ainda precisam ser validadas?'
];

test.beforeEach(async ({ page }) => {
  await page.goto(previewPath);
  await expect(page.locator('#preview')).toBeVisible();
  await expect(page.locator('#loading')).toBeHidden();
});

test('mantém o layout dentro da viewport', async ({ page }) => {
  const layout = await page.evaluate(() => ({
    clientWidth: document.documentElement.clientWidth,
    scrollWidth: document.documentElement.scrollWidth
  }));

  expect(layout.scrollWidth).toBeLessThanOrEqual(layout.clientWidth);

  const primaryAction = page.locator('.primary-action');
  const actionBox = await primaryAction.boundingBox();
  expect(actionBox).not.toBeNull();
  expect(actionBox.width).toBeGreaterThanOrEqual(44);
  expect(actionBox.height).toBeGreaterThanOrEqual(44);

  const undersizedTargets = await page.locator('a, button, input, textarea, summary').evaluateAll(
    (elements) => elements
      .filter((element) => {
        const style = getComputedStyle(element);
        const rect = element.getBoundingClientRect();
        return style.visibility !== 'hidden' && style.display !== 'none' && rect.width > 0 && rect.height > 0;
      })
      .map((element) => {
        const rect = element.getBoundingClientRect();
        return {
          label: element.getAttribute('aria-label') ?? element.textContent?.trim() ?? element.tagName,
          width: rect.width,
          height: rect.height
        };
      })
      .filter(({ width, height }) => width < 44 || height < 44)
  );

  expect(undersizedTargets).toEqual([]);
});

test('mantém todos os links navegáveis e com destinos existentes', async ({ page }) => {
  const links = await page.locator('a[href]').evaluateAll((elements) =>
    elements.map((element) => element.getAttribute('href'))
  );

  expect(links.length).toBeGreaterThan(0);

  for (const href of links) {
    expect(href).toBeTruthy();

    if (href.startsWith('#')) {
      await expect(page.locator(href)).toHaveCount(1);
      continue;
    }

    const response = await page.request.get(href);
    expect(response.ok(), `Link indisponível: ${href}`).toBeTruthy();
  }

  await page.locator('a[href="#contato"]').click();
  await expect(page).toHaveURL(/#contato$/);
  await expect(page.locator('#contato')).toBeInViewport();
});

test('não apresenta violações automáticas de acessibilidade WCAG A e AA', async ({ page }) => {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();

  expect(results.violations).toEqual([]);
});

test('carrega sem erros de console ou exceções de página', async ({ page }) => {
  const issues = [];
  page.on('console', (message) => {
    if (message.type() === 'error') issues.push(`console: ${message.text()}`);
  });
  page.on('pageerror', (error) => issues.push(`pageerror: ${error.message}`));

  await page.reload();
  await expect(page.locator('#preview')).toBeVisible();
  await expect(page.locator('#loading')).toBeHidden();

  expect(issues).toEqual([]);
});

test('mantém navegação por teclado e foco visível', async ({ page }) => {
  await page.keyboard.press('Tab');
  await expect(page.locator('.demo-brand')).toBeFocused();

  const brandFocus = await page.locator('.demo-brand').evaluate((element) => {
    const style = getComputedStyle(element);
    return { outlineStyle: style.outlineStyle, outlineWidth: style.outlineWidth };
  });
  expect(brandFocus).toEqual({ outlineStyle: 'solid', outlineWidth: '3px' });

  await page.keyboard.press('Tab');
  await expect(page.locator('.primary-action')).toBeFocused();
});

test('adapta o FAQ editorial para uma interação Quiet em telas estreitas', async ({ page }) => {
  const viewport = page.viewportSize();
  const editorial = page.locator('[data-faq-editorial]');
  const quiet = page.locator('[data-faq-mobile]');

  if (viewport.width >= 900) {
    await expect(editorial).toBeVisible();
    await expect(quiet).toBeHidden();

    const tabs = editorial.getByRole('tab');
    await expect(tabs).toHaveCount(3);
    for (const [index, question] of faqQuestions.entries()) {
      const number = String(index + 1).padStart(2, '0');
      await expect(tabs.nth(index)).toHaveAccessibleName(`${number} ${question}`);
    }
    await tabs.first().focus();
    await page.keyboard.press('End');
    await expect(tabs.nth(2)).toBeFocused();
    await expect(tabs.nth(2)).toHaveAttribute('aria-selected', 'true');
    await expect(editorial.getByRole('tabpanel')).toHaveAttribute('aria-labelledby', 'faq-question-2');
    await expect(editorial.getByRole('tabpanel').locator('h3')).toContainText('informações ainda precisam');
    expect(await editorial.getByRole('tabpanel').evaluate((panel) => panel.getAnimations({ subtree: true }).length)).toBe(0);
    return;
  }

  await expect(editorial).toBeHidden();
  await expect(quiet).toBeVisible();
  const summaries = quiet.locator('summary');
  await expect(summaries).toHaveCount(3);
  for (const [index, question] of faqQuestions.entries()) {
    await expect(summaries.nth(index)).toHaveAccessibleName(question);
  }
  const details = quiet.locator('details').first();
  await details.locator('summary').click();
  await expect(details).toHaveAttribute('open', '');
  await expect(details.locator('p')).toBeVisible();
});

test('mantém a caixa editorial fixa durante uma troca de camadas', async ({ page }) => {
  test.skip(page.viewportSize().width < 900, 'A composição editorial só existe em telas largas.');
  const editorial = page.locator('[data-faq-editorial]');
  const panel = editorial.getByRole('tabpanel');
  const switchAnswer = (index) => panel.evaluate((element, targetIndex) => {
    const editorialElement = element.closest('[data-faq-editorial]');
    const contact = document.querySelector('#contato');
    const readLayout = () => ({
      height: editorialElement.getBoundingClientRect().height,
      contactTop: contact.getBoundingClientRect().top + scrollY
    });
    const before = readLayout();
    const tab = editorialElement.querySelectorAll('[role="tab"]')[targetIndex];
    tab.dispatchEvent(new MouseEvent('click', {
      bubbles: true,
      cancelable: true,
      detail: 1,
      view: window
    }));
    const animations = element.getAnimations({ subtree: true });

    return {
      before,
      after: readLayout(),
      animationCount: animations.length,
      contentCount: element.querySelectorAll('.faq-answer-content').length,
      frameProperties: animations.flatMap((animation) =>
        animation.effect.getKeyframes().flatMap((frame) => Object.keys(frame))
      )
    };
  }, index);
  const expectStableLayout = ({ before, after }) => {
    expect(before.height).toBe(440);
    expect(after.height).toBe(before.height);
    expect(Math.abs(after.contactTop - before.contactTop)).toBeLessThan(0.02);
  };

  const during = await switchAnswer(1);
  expect(during.animationCount).toBe(2);
  expect(during.contentCount).toBe(2);
  expect(during.frameProperties).toEqual(expect.arrayContaining(['opacity', 'transform']));
  expect(during.frameProperties).not.toContain('filter');
  expectStableLayout(during);

  await expect(panel.locator('.faq-answer-content')).toHaveCount(1);
  const secondSwitch = await switchAnswer(2);
  expectStableLayout(secondSwitch);
  await expect(panel.locator('.faq-answer-content')).toHaveCount(1);
});

test('reduz a troca editorial a uma dissolução sem deslocamento', async ({ page }) => {
  test.skip(page.viewportSize().width < 900, 'A composição editorial só existe em telas largas.');
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.reload();
  await expect(page.locator('#preview')).toBeVisible();
  const panel = page.getByRole('tabpanel');

  const keyframes = await panel.evaluate((element) => {
    // Capture the 120 ms reduced-motion animation before the browser can finish and clean it up.
    const tab = element.closest('[data-faq-editorial]').querySelectorAll('[role="tab"]')[1];
    tab.dispatchEvent(new MouseEvent('click', {
      bubbles: true,
      cancelable: true,
      detail: 1,
      view: window
    }));

    return element
      .getAnimations({ subtree: true })
      .flatMap((animation) => animation.effect.getKeyframes());
  });
  expect(keyframes.length).toBeGreaterThan(0);
  expect(keyframes.some((frame) => 'transform' in frame || 'filter' in frame)).toBe(false);
  expect(keyframes.every((frame) => 'opacity' in frame)).toBe(true);
});

test('acomoda todas as respostas na altura editorial fixa', async ({ page }) => {
  test.skip(page.viewportSize().width < 900, 'A composição editorial só existe em telas largas.');

  for (const width of [900, 1024, 1280]) {
    await page.setViewportSize({ width, height: 900 });
    await page.reload();
    await expect(page.locator('#preview')).toBeVisible();
    const editorial = page.locator('[data-faq-editorial]');
    await expect(editorial).toBeVisible();
    expect(await editorial.evaluate((element) => element.getBoundingClientRect().height)).toBe(440);

    const fits = await editorial.evaluate((element) => [...element.querySelectorAll('[role="tab"]')].map((tab) => {
      tab.dispatchEvent(new MouseEvent('click', {
        bubbles: true,
        cancelable: true,
        detail: 1,
        view: window
      }));
      const content = element.querySelector('.faq-answer-content[data-active]');

      return {
        clientHeight: content.clientHeight,
        scrollHeight: content.scrollHeight
      };
    }));

    for (const [index, fit] of fits.entries()) {
      expect(fit.scrollHeight, `Conteúdo cortado em ${width}px na resposta ${index + 1}`).toBeLessThanOrEqual(fit.clientHeight);
    }
  }
});

test('mantém continuidade ao reverter rapidamente o FAQ Quiet', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.reload();
  await expect(page.locator('#preview')).toBeVisible();
  const details = page.locator('[data-faq-mobile] details').first();
  const result = await details.evaluate((element) => {
    const summary = element.querySelector('summary');
    const activate = () => summary.dispatchEvent(new MouseEvent('click', {
      bubbles: true,
      cancelable: true,
      detail: 1,
      view: window
    }));

    activate();
    const openingAnimations = element.getAnimations({ subtree: true });
    openingAnimations.forEach((animation) => {
      animation.currentTime = 70;
    });
    const beforeReverse = element.getBoundingClientRect().height;
    activate();
    const afterReverse = element.getBoundingClientRect().height;

    return {
      animationCount: openingAnimations.length,
      delta: Math.abs(afterReverse - beforeReverse),
    };
  });

  expect(result.animationCount).toBe(2);
  expect(result.delta).toBeLessThan(2);
  await expect(details).not.toHaveAttribute('open', '');
  await expect(details).not.toHaveAttribute('style', /height|overflow/);
});

test('opera o FAQ Quiet com Enter e Espaço sem perder o foco', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.reload();
  await expect(page.locator('#preview')).toBeVisible();
  const details = page.locator('[data-faq-mobile] details').first();
  const summary = details.locator('summary');

  await summary.focus();
  await expect(summary).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(details).toHaveAttribute('open', '');
  await expect(details).not.toHaveAttribute('style', /height|overflow/);
  await expect(summary).toBeFocused();

  await page.keyboard.press('Space');
  await expect(details).not.toHaveAttribute('open', '');
  await expect(details).not.toHaveAttribute('style', /height|overflow/);
  await expect(summary).toBeFocused();
});

test('abre o FAQ Quiet sem movimento espacial quando solicitado', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.reload();
  await expect(page.locator('#preview')).toBeVisible();
  const details = page.locator('[data-faq-mobile] details').first();

  await details.locator('summary').click();
  await expect(details).toHaveAttribute('open', '');
  await expect(details).not.toHaveAttribute('style', /height|overflow/);
  const spatialAnimations = await details.evaluate((element) => element
    .getAnimations({ subtree: true })
    .filter((animation) => animation.effect.getKeyframes().some((frame) =>
      ['height', 'transform', 'translate', 'scale', 'rotate'].some((property) => property in frame)
    )).length);
  expect(spatialAnimations).toBe(0);
});

test('remove deslocamentos sem apagar feedback em movimento reduzido', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.reload();
  await expect(page.locator('#preview')).toBeVisible();

  const motion = await page.evaluate(() => {
    const reveal = document.querySelector('[data-reveal]');
    const interactive = document.querySelector('[data-motion-interactive]');
    const loader = document.querySelector('.loader');
    const revealStyle = getComputedStyle(reveal);
    const interactiveStyle = getComputedStyle(interactive);
    const loaderStyle = getComputedStyle(loader);

    return {
      rootClass: document.documentElement.className,
      revealOpacity: revealStyle.opacity,
      revealTransform: revealStyle.transform,
      interactiveTransition: interactiveStyle.transitionProperty.split(', ').sort(),
      loaderAnimation: loaderStyle.animationName
    };
  });

  expect(motion.rootClass).toContain('motion-reduced');
  expect(motion.revealOpacity).toBe('1');
  expect(motion.revealTransform).toBe('none');
  expect(motion.interactiveTransition).not.toContain('transform');
  expect(motion.interactiveTransition).toEqual(['background-color', 'border-color', 'box-shadow']);
  expect(motion.loaderAnimation).toBe('none');
});

test('preserva as proteções do preview privado', async ({ page }) => {
  await expect(page.locator('meta[name="robots"]')).toHaveAttribute(
    'content',
    'noindex, nofollow, noarchive'
  );
  await expect(page.locator('form input')).toBeDisabled();
  await expect(page.locator('form textarea')).toBeDisabled();
  await expect(page.locator('form button')).toBeDisabled();
  await expect(page.locator('#expiration')).toHaveAttribute('datetime', previewFixtureDatePattern);
});

const previewFixtureDatePattern = /^2099-12-31T23:59:59Z$/;
