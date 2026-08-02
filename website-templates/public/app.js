const token = window.location.pathname.split('/').filter(Boolean).at(-1);
const preview = document.querySelector('#preview');
const loading = document.querySelector('#loading');
const error = document.querySelector('#error');

function setText(selector, value) {
  const element = document.querySelector(selector);
  if (element) element.textContent = value;
}

function showError() {
  loading.hidden = true;
  preview.hidden = true;
  error.hidden = false;
}

async function loadPreview() {
  if (!token || token.length < 24) {
    showError();
    return;
  }

  try {
    const response = await fetch(`/api/previews/${encodeURIComponent(token)}`);
    if (!response.ok) throw new Error('Preview unavailable');
    const data = await response.json();

    setText('#notice', data.notice);
    setText('#brand-name', data.businessName);
    setText('#footer-name', data.businessName);
    setText('#segment', data.segment);
    setText('#location', `${data.city} · ${data.state}`);
    setText('#hero-title', data.heroTitle);
    setText('#hero-introduction', data.heroIntroduction);

    const expiration = new Intl.DateTimeFormat('pt-BR', { dateStyle: 'long' })
      .format(new Date(data.expiresAt));
    setText('#expiration', expiration);
    document.querySelector('#expiration')?.setAttribute('datetime', data.expiresAt);

    const services = document.querySelector('#services');
    data.placeholderServices.forEach((service, index) => {
      const article = document.createElement('article');
      const number = document.createElement('span');
      const heading = document.createElement('h3');
      const description = document.createElement('p');
      article.dataset.reveal = '';
      number.textContent = String(index + 1).padStart(2, '0');
      heading.textContent = service;
      description.textContent = 'Área reservada para informações confirmadas pela empresa.';
      article.append(number, heading, description);
      services.append(article);
    });

    loading.hidden = true;
    preview.hidden = false;
  } catch {
    showError();
  }
}

void loadPreview();
