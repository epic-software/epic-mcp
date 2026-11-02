export async function render(container, headers) {
  const title = document.createElement('h2');
  title.textContent = 'Prompt efficiency';
  const description = document.createElement('p');
  description.textContent = 'Baseline rule scores and process-local evaluation totals.';
  const output = document.createElement('p');
  const refresh = document.createElement('button');
  refresh.textContent = 'Refresh metrics';
  const update = async () => {
    const response = await fetch('/api/actions/prompt.metrics.read', { method: 'POST', headers, body: '{}' });
    if (!response.ok) { output.textContent = 'Metrics are unavailable.'; return; }
    const metrics = await response.json();
    output.textContent = metrics.evaluations + ' evaluations, ' + metrics.characters +
      ' characters, average score ' + metrics.averageScore.toFixed(3);
  };
  refresh.addEventListener('click', update);
  container.replaceChildren(title, description, output, refresh);
  await update();
}
