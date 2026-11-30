export const DEMO_TERMINAL_STATUS_LABELS = {
  normal: 'Normal Çalışma',
  'planned-maintenance': 'Planlı Bakım',
  'service-open': 'Servis Kaydı Açık',
} as const

export type DemoTerminalStatus = keyof typeof DEMO_TERMINAL_STATUS_LABELS

export interface DemoFillingIsland {
  readonly id: string
  readonly name: string
}

export interface DemoTerminalSummary {
  readonly id: string
  readonly name: string
  readonly region: string
  readonly status: DemoTerminalStatus
  readonly islands: readonly DemoFillingIsland[]
  readonly assetCount: number
}

export const DEMO_TERMINALS: readonly DemoTerminalSummary[] = [
  {
    id: 'term-marmara',
    name: 'Marmara Dolum Terminali (Örnek)',
    region: 'Kuzeybatı Bölgesi',
    status: 'normal',
    islands: [
      { id: 'marmara-ada-01', name: 'Dolum Adası 1' },
      { id: 'marmara-ada-02', name: 'Dolum Adası 2' },
      { id: 'marmara-ada-03', name: 'Dolum Adası 3' },
      { id: 'marmara-ada-04', name: 'Dolum Adası 4' },
      { id: 'marmara-ada-05', name: 'Dolum Adası 5' },
      { id: 'marmara-ada-06', name: 'Dolum Adası 6' },
    ],
    assetCount: 22,
  },
  {
    id: 'term-ege',
    name: 'Ege Dağıtım Terminali (Örnek)',
    region: 'Batı Bölgesi',
    status: 'planned-maintenance',
    islands: [
      { id: 'ege-ada-01', name: 'Dolum Adası 1' },
      { id: 'ege-ada-02', name: 'Dolum Adası 2' },
      { id: 'ege-ada-03', name: 'Dolum Adası 3' },
      { id: 'ege-ada-04', name: 'Dolum Adası 4' },
      { id: 'ege-ada-05', name: 'Dolum Adası 5' },
    ],
    assetCount: 18,
  },
  {
    id: 'term-karadeniz',
    name: 'Karadeniz Kıyı Terminali (Örnek)',
    region: 'Kuzey Bölgesi',
    status: 'service-open',
    islands: [
      { id: 'karadeniz-ada-01', name: 'Dolum Adası 1' },
      { id: 'karadeniz-ada-02', name: 'Dolum Adası 2' },
      { id: 'karadeniz-ada-03', name: 'Dolum Adası 3' },
      { id: 'karadeniz-ada-04', name: 'Dolum Adası 4' },
    ],
    assetCount: 14,
  },
  {
    id: 'term-anadolu',
    name: 'İç Anadolu Depolama Terminali (Örnek)',
    region: 'Orta Bölge',
    status: 'normal',
    islands: [
      { id: 'anadolu-ada-01', name: 'Dolum Adası 1' },
      { id: 'anadolu-ada-02', name: 'Dolum Adası 2' },
      { id: 'anadolu-ada-03', name: 'Dolum Adası 3' },
    ],
    assetCount: 10,
  },
]
