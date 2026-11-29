// Tema del manual web antes de pintar la página (script clásico en <head>, sin `defer`: la CSP del panel no permite
// scripts en línea). Usa la misma preferencia que el panel (`impifact.theme` en localStorage, mismo origen): claro salvo
// que la persona haya elegido oscuro; la preferencia del sistema no cuenta, igual que en el panel. La clase `js` deja
// saber a manual.css que los botones del menú y del tema van a funcionar.
(() => {
  let theme = 'light';
  try {
    if (localStorage.getItem('impifact.theme') === 'dark') {
      theme = 'dark';
    }
  } catch {
    // Almacenamiento bloqueado: tema claro.
  }
  document.documentElement.dataset.theme = theme;
  document.documentElement.classList.add('js');
})();
