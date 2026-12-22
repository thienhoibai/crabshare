/** Ảnh nhẹ hơn mức này thì gửi nguyên, thu nhỏ không tiết kiệm được bao nhiêu. */
const KEEP_BELOW_BYTES = 400 * 1024

/**
 * Thu nhỏ ảnh chụp ngay trên máy người dùng trước khi tải lên. Ảnh điện thoại 4–12 MB còn vài trăm KB mà vẫn đọc rõ chữ.
 * Trả về tệp gốc khi không phải ảnh JPEG/PNG/WebP, khi trình duyệt không đọc được, hoặc khi bản thu nhỏ không nhẹ hơn.
 */
export async function compressImage(file: File, maxEdge: number, quality = 0.85): Promise<File> {
  if (!/^image\/(jpeg|png|webp)$/.test(file.type) || file.size <= KEEP_BELOW_BYTES) return file
  let bitmap: ImageBitmap | null = null
  try {
    bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' })
    const scale = Math.min(1, maxEdge / Math.max(bitmap.width, bitmap.height))
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(bitmap.width * scale)
    canvas.height = Math.round(bitmap.height * scale)
    const ctx = canvas.getContext('2d')
    if (!ctx) return file
    // JPEG không có nền trong suốt; không tô trắng thì vùng trong suốt của PNG thành đen.
    ctx.fillStyle = '#ffffff'
    ctx.fillRect(0, 0, canvas.width, canvas.height)
    ctx.imageSmoothingQuality = 'high'
    ctx.drawImage(bitmap, 0, 0, canvas.width, canvas.height)
    const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/jpeg', quality))
    if (!blob || blob.size >= file.size) return file
    return new File([blob], file.name.replace(/\.[^.]+$/, '') + '.jpg', { type: 'image/jpeg', lastModified: file.lastModified })
  } catch {
    return file
  } finally {
    bitmap?.close()
  }
}
