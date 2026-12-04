interface BrimViewContext {
  width: number; height: number; dpi: number;
  visible: boolean; focused: boolean; reducedMotion: boolean;
  language: string; fontFamily: string; fontSize: number;
  colors: { primary: string; secondary: string; surface: string; accent: string };
  inputOwnership: { tab: 'view'; copy: 'view'; escape: 'host' | 'view' };
  viewState?: unknown;
}
interface BrimView {
  readonly version: 1;
  sendEvent(name: string, payload?: unknown): void;
  onState(listener: (state: unknown) => void): () => void;
  onContext(listener: (context: BrimViewContext) => void): () => void;
  setViewState(state: unknown): void;
}
declare const brimView: BrimView;
