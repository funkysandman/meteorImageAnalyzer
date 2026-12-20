(() => {
    const image = document.getElementById('viewer-image');
    const source = document.getElementById('viewer-source');
    const stage = document.getElementById('viewer-stage');
    const glass = document.getElementById('magnifier-glass');
    const toggle = document.getElementById('magnifier-toggle');
    const details = document.getElementById('viewer-details');
    const zoom = 3;
    let enabled = false;

    glass.style.backgroundImage = `url("${source.getAttribute('href')}")`;
    glass.style.backgroundSize = `${image.viewBox.baseVal.width * zoom}px ${image.viewBox.baseVal.height * zoom}px`;

    function setEnabled(value) {
        enabled = value;
        toggle.setAttribute('aria-pressed', String(enabled));
        if (!enabled) glass.hidden = true;
    }

    function moveGlass(event) {
        if (!enabled) return;
        const matrix = image.getScreenCTM();
        if (!matrix) return;
        const point = new DOMPoint(event.clientX, event.clientY).matrixTransform(matrix.inverse());
        const bounds = image.viewBox.baseVal;
        if (point.x < bounds.x || point.y < bounds.y || point.x > bounds.x + bounds.width || point.y > bounds.y + bounds.height) {
            glass.hidden = true;
            return;
        }
        const stageBounds = stage.getBoundingClientRect();
        glass.hidden = false;
        const halfWidth = glass.offsetWidth / 2;
        const halfHeight = glass.offsetHeight / 2;
        glass.style.left = `${event.clientX - stageBounds.left - halfWidth}px`;
        glass.style.top = `${event.clientY - stageBounds.top - halfHeight}px`;
        glass.style.backgroundPosition = `${halfWidth - point.x * zoom}px ${halfHeight - point.y * zoom}px`;
    }

    toggle.addEventListener('click', () => setEnabled(!enabled));
    image.addEventListener('pointerdown', event => {
        setEnabled(!enabled);
        moveGlass(event);
    });
    image.addEventListener('pointermove', moveGlass);
    image.addEventListener('pointerleave', () => { glass.hidden = true; });
    document.querySelector('.viewer-form').addEventListener('invalid', () => { details.open = true; }, true);
})();
