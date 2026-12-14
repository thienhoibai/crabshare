import { clsx, type ClassValue } from 'clsx'
import { twMerge } from 'tailwind-merge'

/** Gộp class an toàn giữa utility classes và bộ kit `.rd` / `op-*`. */
export function cn(...inputs: ClassValue[]) {
  return twMerge(clsx(inputs))
}
