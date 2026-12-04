let active = false, frames = 0, points = [], dirty = true, restoredViewState = false, previewMotion = false;
const canvas = document.querySelector('#plot'), ctx = canvas.getContext('2d');
document.querySelector('#increment').onclick = () => brimView.sendEvent('increment');
document.querySelector('#motion').onclick = event => {
  previewMotion = !previewMotion;
  event.currentTarget.setAttribute('aria-pressed', String(previewMotion));
  event.currentTarget.textContent = previewMotion ? 'Stop motion preview' : 'Preview motion';
  active = !!window.studioContext?.visible && (!window.studioContext.reducedMotion || previewMotion);
};
brimView.onState(state => { document.querySelector('#count').textContent = String(state.count); points = state.points ?? []; dirty = true; });
brimView.onContext(context => {
  window.studioContext = context;
  active = context.visible && (!context.reducedMotion || previewMotion);
  document.querySelector('#context').textContent = Math.round(context.width) + ' × ' + Math.round(context.height) + ' DIP · ' + context.dpi + ' DPI · ' + context.language;
  // Restore once on document creation. Assigning value on every context update
  // would interrupt an active IME composition and replace the user's selection.
  if (!restoredViewState) {
    restoredViewState = true;
    if (typeof context.viewState?.text === 'string') document.querySelector('#entry').value = context.viewState.text;
  }
});
document.querySelector('#entry').addEventListener('input', event => brimView.setViewState({ text: event.target.value }));
function draw() {
  if (active || dirty || frames === 0) {
    ctx.clearRect(0, 0, canvas.width, canvas.height); ctx.strokeStyle = '#48cbb3'; ctx.lineWidth = 4; ctx.beginPath();
    points.forEach((value, index) => { const x = index * 90 + 10, y = 140 - value - Math.sin(frames / 20 + index) * 8; if (!index) ctx.moveTo(x, y); else ctx.lineTo(x, y); });
    ctx.stroke(); frames++; dirty = false;
  }
  window.studioFrames = frames; requestAnimationFrame(draw);
}
draw();
// Internal reordering uses Pointer Events. The WPF composition control does not
// forward the native OLE drop target required by HTML Drag and Drop.
let dragged, dragX = 0, dragY = 0, dragPointer = null;
const cards = document.querySelector('#cards');
cards.addEventListener('pointerdown', event => {
  const tile = event.target.closest('.tile');
  if (!tile || event.button !== 0 || !event.isPrimary || dragged) return;
  dragPointer = event.pointerId;
  dragged = tile; dragX = event.clientX; dragY = event.clientY;
  cards.setPointerCapture(event.pointerId); event.preventDefault();
});
cards.addEventListener('pointerup', event => {
  if (event.pointerId !== dragPointer) return;
  const bounds = cards.getBoundingClientRect();
  if (dragged && Math.hypot(event.clientX - dragX, event.clientY - dragY) > 6 && event.clientX >= bounds.left && event.clientX <= bounds.right && event.clientY >= bounds.top && event.clientY <= bounds.bottom) cards.append(dragged);
  dragged = null; dragPointer = null;
  if (cards.hasPointerCapture(event.pointerId)) cards.releasePointerCapture(event.pointerId);
});
cards.addEventListener('pointercancel', event => { if (event.pointerId === dragPointer) { dragged = null; dragPointer = null; } });
