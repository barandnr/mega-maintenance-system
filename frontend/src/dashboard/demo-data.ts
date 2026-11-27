export interface DemoKpiItem {
  id: string
  label: string
  value: string
  note: string
}

export interface DemoTerminalSummary {
  id: string
  name: string
  region: string
  islandCount: number
  assetCount: number
  status: 'normal' | 'planned-maintenance' | 'service-open'
  statusLabel: string
}

export interface DemoMaintenanceRecord {
  id: string
  code: string
  title: string
  terminalName: string
  islandLabel: string
  kind: 'Bakım Planı' | 'Teknik Servis'
  scheduledDate: string
  statusLabel: string
}

export const DEMO_KPIS: readonly DemoKpiItem[] = [
  {
    id: 'terminals',
    label: 'Örnek Terminaller',
    value: '4',
    note: 'Sentetik tesis görünümü',
  },
  {
    id: 'islands',
    label: 'Dolum Adaları',
    value: '18',
    note: 'Terminal → Ada yapısı',
  },
  {
    id: 'assets',
    label: 'İzlenen Ekipmanlar',
    value: '64',
    note: 'Sayaç, pompa ve kontrol birimleri',
  },
  {
    id: 'open-work',
    label: 'Açık Bakım / Servis',
    value: '7',
    note: '4 planlı bakım · 3 örnek talep',
  },
] as const

export const DEMO_TERMINALS: readonly DemoTerminalSummary[] = [
  {
    id: 'term-marmara',
    name: 'Marmara Dolum Terminali (Örnek)',
    region: 'Kuzeybatı Bölgesi',
    islandCount: 6,
    assetCount: 22,
    status: 'normal',
    statusLabel: 'Normal Çalışma',
  },
  {
    id: 'term-ege',
    name: 'Ege Dağıtım Terminali (Örnek)',
    region: 'Batı Bölgesi',
    islandCount: 5,
    assetCount: 18,
    status: 'planned-maintenance',
    statusLabel: 'Planlı Bakım',
  },
  {
    id: 'term-karadeniz',
    name: 'Karadeniz Kıyı Terminali (Örnek)',
    region: 'Kuzey Bölgesi',
    islandCount: 4,
    assetCount: 14,
    status: 'service-open',
    statusLabel: 'Servis Kaydı Açık',
  },
  {
    id: 'term-anadolu',
    name: 'İç Anadolu Depolama Terminali (Örnek)',
    region: 'Orta Bölge',
    islandCount: 3,
    assetCount: 10,
    status: 'normal',
    statusLabel: 'Normal Çalışma',
  },
] as const

export const DEMO_MAINTENANCE_RECORDS: readonly DemoMaintenanceRecord[] = [
  {
    id: 'rec-1',
    code: 'ÖRN-BKM-104',
    title: 'Periyodik sayaç kalibrasyon kontrolü',
    terminalName: 'Ege Dağıtım Terminali (Örnek)',
    islandLabel: 'Dolum Adası 2',
    kind: 'Bakım Planı',
    scheduledDate: '30 Kasım 2026',
    statusLabel: 'Planlandı (Örnek)',
  },
  {
    id: 'rec-2',
    code: 'ÖRN-SRV-209',
    title: 'Dolum kolu basınç sensörü incelemesi',
    terminalName: 'Karadeniz Kıyı Terminali (Örnek)',
    islandLabel: 'Dolum Adası 1',
    kind: 'Teknik Servis',
    scheduledDate: '28 Kasım 2026',
    statusLabel: 'İncelemede (Örnek)',
  },
  {
    id: 'rec-3',
    code: 'ÖRN-BKM-112',
    title: 'Otomasyon kontrol ünitesi aylık doğrulama',
    terminalName: 'Marmara Dolum Terminali (Örnek)',
    islandLabel: 'Dolum Adası 4',
    kind: 'Bakım Planı',
    scheduledDate: '02 Aralık 2026',
    statusLabel: 'Yaklaşıyor (Örnek)',
  },
] as const
