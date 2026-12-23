import {
  AudioWaveform, BatteryCharging, Beer, Bot, ChevronsRight, Cloud, CloudFog, CloudRain, Cog, Cylinder, DoorOpen,
  Droplet, Factory, Fan, Flame, FlaskConical, Fuel, Funnel, Gauge, GlassWater, Hash, Heater, Leaf, Lightbulb, Milk,
  Package, Percent, Pipette, Plug, Radiation, Recycle, RotateCw, Ruler, ShieldCheck, Siren, Snowflake, SolarPanel,
  Sprout, Sun, Target, TestTube, Thermometer, Timer, TriangleAlert, Truck, Users, Vibrate, Volume2, Waves, Weight,
  Wheat, Wind, Wrench, Zap,
  type LucideIcon,
} from 'lucide-react';
import type { ProcessIcon, TagConfig } from '../bridge/contracts';

type IconName = Exclude<ProcessIcon, 'none'>;

/** O Record obriga a ter uma entrada por ícone do contrato: faltou um, o TypeScript não compila. */
export const PROCESS_ICONS: Record<IconName, { label: string; icon: LucideIcon }> = {
  humidity: { label: 'Umidade', icon: Droplet },
  temperature: { label: 'Temperatura', icon: Flame },
  thermometer: { label: 'Termômetro', icon: Thermometer },
  cooling: { label: 'Refrigeração', icon: Snowflake },
  wind: { label: 'Vento e ar', icon: Wind },
  light: { label: 'Luminosidade', icon: Sun },
  rain: { label: 'Chuva', icon: CloudRain },
  sound: { label: 'Ruído', icon: Volume2 },
  electricity: { label: 'Eletricidade', icon: Zap },
  energy: { label: 'Consumo de energia', icon: Plug },
  battery: { label: 'Bateria', icon: BatteryCharging },
  solar: { label: 'Energia solar', icon: SolarPanel },
  lamp: { label: 'Iluminação', icon: Lightbulb },
  frequency: { label: 'Frequência', icon: AudioWaveform },
  pressure: { label: 'Pressão', icon: Gauge },
  level: { label: 'Nível', icon: Waves },
  flow: { label: 'Vazão', icon: ChevronsRight },
  volume: { label: 'Volume', icon: Cylinder },
  water: { label: 'Água', icon: GlassWater },
  fuel: { label: 'Combustível', icon: Fuel },
  gas: { label: 'Gás', icon: Cloud },
  steam: { label: 'Vapor', icon: CloudFog },
  filter: { label: 'Filtro', icon: Funnel },
  motor: { label: 'Motor', icon: Cog },
  fan: { label: 'Ventilador', icon: Fan },
  speed: { label: 'Rotação', icon: RotateCw },
  vibration: { label: 'Vibração', icon: Vibrate },
  heater: { label: 'Aquecedor', icon: Heater },
  robot: { label: 'Robô', icon: Bot },
  maintenance: { label: 'Manutenção', icon: Wrench },
  production: { label: 'Peças produzidas', icon: Package },
  counter: { label: 'Contador', icon: Hash },
  weight: { label: 'Peso', icon: Weight },
  time: { label: 'Tempo', icon: Timer },
  distance: { label: 'Distância', icon: Ruler },
  percent: { label: 'Percentual', icon: Percent },
  target: { label: 'Meta', icon: Target },
  factory: { label: 'Fábrica', icon: Factory },
  truck: { label: 'Expedição', icon: Truck },
  chemistry: { label: 'Química', icon: FlaskConical },
  ph: { label: 'pH', icon: TestTube },
  dosing: { label: 'Dosagem', icon: Pipette },
  agriculture: { label: 'Cultivo', icon: Sprout },
  environment: { label: 'Meio ambiente', icon: Leaf },
  grain: { label: 'Grãos', icon: Wheat },
  dairy: { label: 'Laticínios', icon: Milk },
  beverage: { label: 'Bebidas', icon: Beer },
  recycling: { label: 'Reciclagem', icon: Recycle },
  safety: { label: 'Proteção', icon: ShieldCheck },
  warning: { label: 'Atenção', icon: TriangleAlert },
  siren: { label: 'Sirene', icon: Siren },
  radiation: { label: 'Radiação', icon: Radiation },
  door: { label: 'Porta', icon: DoorOpen },
  people: { label: 'Pessoas', icon: Users },
};

export const ICON_GROUPS: { name: string; icons: IconName[] }[] = [
  { name: 'Ambiente', icons: ['humidity', 'temperature', 'thermometer', 'cooling', 'wind', 'light', 'rain', 'sound'] },
  { name: 'Energia', icons: ['electricity', 'energy', 'battery', 'solar', 'lamp', 'frequency'] },
  { name: 'Fluidos', icons: ['pressure', 'level', 'flow', 'volume', 'water', 'fuel', 'gas', 'steam', 'filter'] },
  { name: 'Máquinas', icons: ['motor', 'fan', 'speed', 'vibration', 'heater', 'robot', 'maintenance'] },
  { name: 'Produção', icons: ['production', 'counter', 'weight', 'time', 'distance', 'percent', 'target', 'factory', 'truck'] },
  { name: 'Processo', icons: ['chemistry', 'ph', 'dosing', 'agriculture', 'environment', 'grain', 'dairy', 'beverage', 'recycling'] },
  { name: 'Segurança', icons: ['safety', 'warning', 'siren', 'radiation', 'door', 'people'] },
];

// O nome diz mais que a unidade ("Umidade" em %), por isso é verificado primeiro.
const BY_NAME: [RegExp, IconName][] = [
  [/umidade/, 'humidity'],
  [/temperatura/, 'temperature'],
  [/pressao/, 'pressure'],
  [/nivel/, 'level'],
  [/vazao/, 'flow'],
  [/volume/, 'volume'],
  [/corrente|tensao|potencia/, 'electricity'],
  [/energia|consumo/, 'energy'],
  [/bateria/, 'battery'],
  [/frequencia/, 'frequency'],
  [/vibracao/, 'vibration'],
  [/velocidade|rotacao/, 'speed'],
  [/\bph\b/, 'ph'],
  [/\bpeso\b/, 'weight'],
  [/producao|\bpecas\b/, 'production'],
];
const BY_UNIT: [IconName, string[]][] = [
  ['temperature', ['°c', 'ºc', '°f', 'ºf']],
  ['pressure', ['bar', 'mbar', 'psi', 'pa', 'kpa', 'mpa', 'mca', 'kgf/cm²', 'kgf/cm2']],
  ['electricity', ['a', 'ma', 'v', 'mv', 'kv', 'w', 'kw', 'va', 'kva']],
  ['energy', ['wh', 'kwh', 'mwh']],
  ['frequency', ['hz', 'khz']],
  ['flow', ['l/s', 'l/min', 'l/h', 'm³/h', 'm3/h', 'm³/s', 'm3/s']],
  ['volume', ['l', 'ml', 'm³', 'm3']],
  ['speed', ['rpm']],
  ['weight', ['g', 'kg', 't']],
  ['light', ['lx', 'lux']],
  ['sound', ['db']],
  ['ph', ['ph']],
];

/** Palpite inicial pelo nome e pela unidade da tag; quem monta a tela pode trocar. */
export function suggestIcon(tag: TagConfig | undefined): ProcessIcon {
  if (!tag) return 'none';
  const name = tag.name.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
  const unit = tag.unit.trim().toLowerCase();
  return BY_NAME.find(([pattern]) => pattern.test(name))?.[1] ?? BY_UNIT.find(([, units]) => units.includes(unit))?.[0] ?? 'none';
}
