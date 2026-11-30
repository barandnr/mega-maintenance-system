import { DEMO_TERMINALS } from '@/terminals/demo-terminals'
import { DEMO_EQUIPMENT } from '@/terminals/demo-equipment'

export interface DemoKpiItem {
  id: string
  label: string
  value: string
  note: string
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
    value: String(DEMO_TERMINALS.length),
    note: 'Sentetik tesis görünümü',
  },
  {
    id: 'islands',
    label: 'Dolum Adaları',
    value: String(DEMO_TERMINALS.reduce((total, terminal) => total + terminal.islands.length, 0)),
    note: 'Sentetik dolum adası sayısı',
  },
  {
    id: 'assets',
    label: 'İzlenen Ekipmanlar',
    value: String(DEMO_EQUIPMENT.length),
    note: 'Sentetik terminal envanteri',
  },
  {
    id: 'open-work',
    label: 'Açık Bakım / Servis',
    value: '7',
    note: '4 planlı bakım · 3 örnek talep',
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
