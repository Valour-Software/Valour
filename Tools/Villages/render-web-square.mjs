// Render one flattened promotional scene. Only the finished scene belongs in wwwroot.
import { createHash } from 'node:crypto';
import { readFile, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';

const client = new URL('../../Valour/Client/wwwroot/', import.meta.url);
const tiles = JSON.parse(await readFile(new URL('tilesets/exterior-tileset-0.json', client), 'utf8'));
const png = await readFile(process.argv[2] ?? new URL('media/villages/library-atlas.png', client));
if (createHash('sha256').update(png).digest('hex') !== tiles.imageSha256)
    throw new Error('The private atlas must match the checked-in village manifest.');

const { chromium } = await import(process.env.PLAYWRIGHT_MODULE || 'playwright');
const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH });
try {
    const page = await browser.newPage();
    const result = await page.evaluate(async ({ png, definitions, tileSize }) => {
        const image = new Image();
        image.src = 'data:image/png;base64,' + png;
        await image.decode();
        const art = new Map(definitions.map(tile => [tile.Key, tile]));
        const canvas = document.createElement('canvas');
        const cols = 56, rows = 24;
        canvas.width = cols * tileSize;
        canvas.height = rows * tileSize;
        const ctx = canvas.getContext('2d');
        ctx.imageSmoothingEnabled = false;

        // Coordinates are the top-left corner of a tile in the map.
        function place(key, x, y) {
            const { X, Y, Width, Height } = art.get(key);
            const w = Width * tileSize, h = Height * tileSize;
            ctx.drawImage(image, X * tileSize, Y * tileSize, w, h, x * tileSize, y * tileSize, w, h);
        }

        for (let y = 0; y < rows; y++) {
            for (let x = 0; x < cols; x++) {
                const dx = Math.abs(x - 27.5);
                const plaza = dx < 6 && y >= 8 && y < 21 && dx + Math.abs(y - 14) < 10;
                const street = (y >= 14 && y < 20) || dx < 2 || (dx > 17 && dx < 21);
                place(plaza || street ? 'pathways.cobblestones' : 'grass.short-grass', x, y);
            }
        }

        for (let x = -1; x < cols; x += 3) {
            place('trees.large-tree', x, 0);
            place('trees.large-tree.with-grass', x + 1, 3);
        }
        place('buildings.apartment-medium-brown', -2, 2);
        place('buildings.house-medium.brown', 6, 0);
        place('buildings.house-medium.blue', 40, 0);
        place('buildings.apartment-medium-grey', 52, 0);
        place('bushes.bush-arch-medium.medium', 26, 4);
        place('decor.stone-fountain', 27, 10);

        for (const side of [0, 1]) {
            const pair = (key, x, y) => place(key, side ? cols - x - art.get(key).Width : x, y);
            pair('trees.large-tree.with-grass', 3, 9);
            pair('trees.large-tree-planter', 15, 7);
            pair('trees.large-tree.with-grass', 21, 5);
            pair('commerce.market-stall', 19, 9);
            pair('garden.flowers.white', 12, 12);
            pair('garden.flowers.pink', 17, 12);
            pair('garden.flowers.red', 23, 7);
            pair('garden.planter.yellow', 25, 11);
            pair('furniture.park-bench', 22, 12);
            pair('furniture.park-bench', 1, 12);
            pair('garden.planter.pink', 9, 19);
            pair('garden.planter.white', 22, 19);
            for (const x of [0, 4, 11, 14, 18, 24]) pair('trees.large-tree', x, 19 + x % 3);
            for (const x of [2, 12, 16, 21]) pair('small-tree.with-grass', x, 21);
        }
        return canvas.toDataURL('image/png').split(',')[1];
    }, { png: png.toString('base64'), definitions: tiles.definitions, tileSize: tiles.tileSize });
    const output = new URL('../../Valour/Web/wwwroot/media/village-square.png', import.meta.url);
    await writeFile(output, Buffer.from(result, 'base64'));
    console.log(fileURLToPath(output));
} finally {
    await browser.close();
}
