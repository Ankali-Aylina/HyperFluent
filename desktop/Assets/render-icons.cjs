const { Resvg } = require('@resvg/resvg-js');
const { readFileSync, writeFileSync } = require('node:fs');
const { join } = require('node:path');

function render(source, destination, preview, width) {
    const svg = readFileSync(join(__dirname, source));
    const png = size => new Resvg(svg, { fitTo: { mode: 'width', value: size } }).render().asPng();
    const sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
    const header = Buffer.alloc(6 + sizes.length * 16);
    header.writeUInt16LE(1, 2);
    header.writeUInt16LE(sizes.length, 4);
    let offset = header.length;
    const frames = sizes.map((size, index) => {
        const bytes = png(size);
        const entry = 6 + index * 16;
        header[entry] = header[entry + 1] = size % 256;
        header.writeUInt16LE(1, entry + 4);
        header.writeUInt16LE(32, entry + 6);
        header.writeUInt32LE(bytes.length, entry + 8);
        header.writeUInt32LE(offset, entry + 12);
        offset += bytes.length;
        return bytes;
    });
    writeFileSync(join(__dirname, destination), Buffer.concat([header, ...frames]));
    if (preview) writeFileSync(join(__dirname, preview), png(width));
}

render('HyperFluent.svg', 'HyperFluent.ico', 'HyperFluent.png', 96);
render('Icons/clipboardSync.svg', 'Clipboard.ico');
render('Icons/share.svg', 'MiDrop.ico', 'Logo.png', 150);
