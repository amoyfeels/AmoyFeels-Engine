export type DockRegion = 'left' | 'right' | 'bottom';

export interface DockPanel {
  id: string;
  title: string;
  region: DockRegion;
  hidden?: boolean;
}

export interface DockLayoutSnapshot {
  panels: Array<Pick<DockPanel, 'id' | 'region' | 'hidden'>>;
  leftW: number;
  rightW: number;
  bottomH: number;
}
