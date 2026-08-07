import { spawn } from 'node:child_process';
import process from 'node:process';
import { chromium } from '@playwright/test';
import lighthouse from 'lighthouse';
import { launch } from 'chrome-launcher';

const previewUrl = 'http://127.0.0.1:4174/preview/preview-quality-test-token';
const minimumScores = {
  accessibility: 0.95,
  'best-practices': 0.9,
  performance: 0.9
};
const maximumTransferBytes = 350_000;

function waitForServer(serverProcess) {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => reject(new Error('O servidor de teste não iniciou a tempo.')), 10_000);

    serverProcess.once('error', reject);
    serverProcess.stdout.on('data', (chunk) => {
      process.stdout.write(chunk);
      if (chunk.toString().includes('Preview test server listening')) {
        clearTimeout(timeout);
        resolve();
      }
    });
  });
}

const serverProcess = spawn(process.execPath, ['tests/preview-server.mjs'], {
  cwd: process.cwd(),
  stdio: ['ignore', 'pipe', 'inherit']
});

let chrome;

try {
  await waitForServer(serverProcess);
  chrome = await launch({
    chromePath: chromium.executablePath(),
    chromeFlags: ['--headless', '--no-sandbox', '--disable-dev-shm-usage']
  });

  const result = await lighthouse(previewUrl, {
    logLevel: 'error',
    onlyCategories: Object.keys(minimumScores),
    output: 'json',
    port: chrome.port
  });

  if (!result) throw new Error('O Lighthouse não retornou um relatório.');

  const failures = [];
  for (const [category, minimumScore] of Object.entries(minimumScores)) {
    const score = result.lhr.categories[category].score;
    console.log(`${category}: ${Math.round(score * 100)}`);
    if (score < minimumScore) {
      failures.push(`${category}: ${score} < ${minimumScore}`);
    }
  }

  const transferBytes = result.lhr.audits['total-byte-weight'].numericValue;
  console.log(`total-byte-weight: ${Math.round(transferBytes)} bytes`);
  if (transferBytes > maximumTransferBytes) {
    failures.push(`total-byte-weight: ${transferBytes} > ${maximumTransferBytes}`);
  }

  if (failures.length > 0) {
    throw new Error(`Orçamentos de qualidade não atendidos:\n${failures.join('\n')}`);
  }
} finally {
  await chrome?.kill();
  serverProcess.kill('SIGTERM');
}
