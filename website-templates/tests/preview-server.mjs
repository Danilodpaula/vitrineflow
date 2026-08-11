import { createReadStream } from 'node:fs';
import { stat } from 'node:fs/promises';
import { createServer } from 'node:http';
import { extname, join, normalize } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('..', import.meta.url));
const publicRoot = join(root, 'public');
const sharedRoot = join(root, 'shared');
const port = Number(process.env.PORT ?? 4174);
const host = process.env.HOST ?? '127.0.0.1';

const previewFixture = {
  notice: 'Conteúdo provisório sujeito à aprovação da empresa.',
  businessName: 'Clima Norte Demonstração',
  segment: 'Climatização e refrigeração',
  city: 'Manaus',
  state: 'AM',
  heroTitle: 'Conforto térmico com atendimento claro',
  heroIntroduction: 'Estrutura demonstrativa para apresentar serviços e facilitar o primeiro contato.',
  expiresAt: '2099-12-31T23:59:59Z',
  placeholderServices: [
    'Instalação de ar-condicionado',
    'Manutenção preventiva',
    'Limpeza técnica'
  ]
};

const contentTypes = {
  '.css': 'text/css; charset=utf-8',
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml'
};

function sendJson(response, statusCode, body) {
  response.writeHead(statusCode, {
    'Cache-Control': 'no-store',
    'Content-Type': contentTypes['.json'],
    'X-Robots-Tag': 'noindex, nofollow, noarchive'
  });
  response.end(JSON.stringify(body));
}

async function sendFile(request, response, filePath) {
  try {
    const fileStat = await stat(filePath);
    if (!fileStat.isFile()) throw new Error('Not a file');

    response.writeHead(200, {
      'Cache-Control': 'no-store',
      'Content-Length': fileStat.size,
      'Content-Type': contentTypes[extname(filePath)] ?? 'application/octet-stream',
      'X-Robots-Tag': 'noindex, nofollow, noarchive'
    });

    if (request.method === 'HEAD') {
      response.end();
      return;
    }

    createReadStream(filePath).pipe(response);
  } catch {
    response.writeHead(404);
    response.end('Not found');
  }
}

const server = createServer(async (request, response) => {
  const url = new URL(request.url ?? '/', `http://${request.headers.host}`);

  if (url.pathname.startsWith('/api/previews/')) {
    sendJson(response, 200, previewFixture);
    return;
  }

  if (url.pathname === '/health') {
    sendJson(response, 200, { status: 'ok' });
    return;
  }

  let filePath;
  if (url.pathname.startsWith('/shared/')) {
    const relativePath = normalize(url.pathname.slice('/shared/'.length));
    filePath = join(sharedRoot, relativePath);
  } else if (url.pathname === '/styles.css' || url.pathname === '/app.js') {
    filePath = join(publicRoot, url.pathname.slice(1));
  } else {
    filePath = join(publicRoot, 'index.html');
  }

  await sendFile(request, response, filePath);
});

server.listen(port, host, () => {
  console.log(`Preview test server listening on http://${host}:${port}`);
});

for (const signal of ['SIGINT', 'SIGTERM']) {
  process.on(signal, () => server.close(() => process.exit(0)));
}
