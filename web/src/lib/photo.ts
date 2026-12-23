/** The sizes BlueID keeps of a person's picture (contract 1.43, 8.7). */
export const photoSizes = [48, 96, 240] as const;

/** The largest square in the middle of a picture. */
export function centerSquare(width: number, height: number): { x: number; y: number; side: number } {
  const side = Math.min(width, height);
  return { x: Math.floor((width - side) / 2), y: Math.floor((height - side) / 2), side };
}

/**
 * Crops a picture to a square and redraws it as a JPEG in each size, as plain base64. Redrawing drops the metadata of the original
 * file (where and when it was taken). Rejects when the browser cannot read the file as a picture.
 */
export async function preparePhoto(file: Blob): Promise<Record<string, string>> {
  const picture = await createImageBitmap(file);
  try {
    const { x, y, side } = centerSquare(picture.width, picture.height);
    const sizes: Record<string, string> = {};
    for (const size of photoSizes) {
      const canvas = document.createElement('canvas');
      canvas.width = canvas.height = size;
      const g = canvas.getContext('2d');
      if (!g) throw new Error('canvas');
      // JPEG has no transparency: without a background, clear parts would turn black.
      g.fillStyle = 'white';
      g.fillRect(0, 0, size, size);
      g.imageSmoothingQuality = 'high';
      g.drawImage(picture, x, y, side, side, 0, 0, size, size);
      sizes[size] = canvas.toDataURL('image/jpeg', 0.9).split(',')[1] ?? '';
    }
    return sizes;
  } finally {
    picture.close();
  }
}
