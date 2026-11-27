export interface DemoRoleOption {
  id: 'mega-personnel' | 'customer-manager'
  label: string
  description: string
}

export const DEMO_ROLES: readonly DemoRoleOption[] = [
  {
    id: 'mega-personnel',
    label: 'MEGA Teknik Sorumlusu (Örnek)',
    description: 'Tüm örnek terminal ve bakım özetlerini önizler.',
  },
  {
    id: 'customer-manager',
    label: 'Müşteri Terminal Yöneticisi (Örnek)',
    description: 'Örnek müşteri portalı görünümünü önizler.',
  },
] as const

export interface DemoSession {
  displayName: string
  roleId: DemoRoleOption['id']
  roleLabel: string
  isDemo: true
}

const storageKey = 'mega-prototype-demo-session'

export function readDemoSession(): DemoSession | null {
  try {
    const raw = sessionStorage.getItem(storageKey)
    if (!raw) return null
    const parsed: unknown = JSON.parse(raw)
    if (
      typeof parsed === 'object' &&
      parsed !== null &&
      'displayName' in parsed &&
      typeof parsed.displayName === 'string' &&
      parsed.displayName.trim().length > 0 &&
      'roleId' in parsed &&
      (parsed.roleId === 'mega-personnel' || parsed.roleId === 'customer-manager') &&
      'roleLabel' in parsed &&
      typeof parsed.roleLabel === 'string' &&
      'isDemo' in parsed &&
      parsed.isDemo === true
    ) {
      return {
        displayName: parsed.displayName,
        roleId: parsed.roleId,
        roleLabel: parsed.roleLabel,
        isDemo: true,
      }
    }
  } catch {
    // Prototip oturumu depolama engellendiğinde de bellek içi durumda çalışır.
  }
  return null
}

export function writeDemoSession(session: DemoSession): void {
  try {
    sessionStorage.setItem(storageKey, JSON.stringify(session))
  } catch {
    // Depolama engellendiğinde mevcut sekmede oturum korunur.
  }
}

export function clearDemoSession(): void {
  try {
    sessionStorage.removeItem(storageKey)
  } catch {
    // Depolama hatasında sessizce bellek state'i temizlenir.
  }
}
