export type DockRegion = 'left' | 'center' | 'right' | 'bottom';

export type DockPresetId = 'studio' | 'play' | 'minimal';

export interface DockPanel {
  id: string;
  title: string;
  icon?: string;
  region: DockRegion;
  hidden?: boolean;
}

export interface DockLayoutSnapshot {
  version: 2;
  panels: Array<Pick<DockPanel, 'id' | 'region' | 'hidden'>>;
  active: Partial<Record<DockRegion, string>>;
  leftW: number;
  rightW: number;
  bottomH: number;
}
