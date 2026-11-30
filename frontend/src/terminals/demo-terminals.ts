export const DEMO_TERMINAL_STATUS_LABELS = {
  normal: 'Normal Çalışma',
  'planned-maintenance': 'Planlı Bakım',
  'service-open': 'Servis Kaydı Açık',
} as const

export type DemoTerminalStatus = keyof typeof DEMO_TERMINAL_STATUS_LABELS

export interface DemoTerminalSummary {
  readonly id: string
  readonly name: string
  readonly region: string
  readonly status: DemoTerminalStatus
  readonly islandCount: number
  readonly assetCount: number
}

export const DEMO_TERMINALS: readonly DemoTerminalSummary[] = [
  {
    id: 'term-marmara',
    name: 'Marmara Dolum Terminali (Örnek)',
    region: 'Kuzeybatı Bölgesi',
    status: 'normal',
    islandCount: 6,
    assetCount: 22,
  },
  {
    id: 'term-ege',
    name: 'Ege Dağıtım Terminali (Örnek)',
    region: 'Batı Bölgesi',
    status: 'planned-maintenance',
    islandCount: 5,
    assetCount: 18,
  },
  {
    id: 'term-karadeniz',
    name: 'Karadeniz Kıyı Terminali (Örnek)',
    region: 'Kuzey Bölgesi',
    status: 'service-open',
    islandCount: 4,
    assetCount: 14,
  },
  {
    id: 'term-anadolu',
    name: 'İç Anadolu Depolama Terminali (Örnek)',
    region: 'Orta Bölge',
    status: 'normal',
    islandCount: 3,
    assetCount: 10,
  },
]
