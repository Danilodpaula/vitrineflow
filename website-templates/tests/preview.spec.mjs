import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

const previewPath = '/preview/preview-quality-test-token';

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
