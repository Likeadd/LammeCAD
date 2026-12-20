type IconName =
  | 'cursor'
  | 'symbol'
  | 'wire'
  | 'text'
  | 'rect'
  | 'line'
  | 'circle'
  | 'hand'
  | 'undo'
  | 'redo'
  | 'grid'
  | 'magnet'
  | 'zoomIn'
  | 'zoomOut'
  | 'fit'
  | 'trash'
  | 'rotate'
  | 'mirror'
  | 'copy'
  | 'download'
  | 'upload'
  | 'plus'
  | 'check'
  | 'alert'
  | 'close'
  | 'search'
  | 'chevronDown'
  | 'help'
  | 'file'
  | 'image'
  | 'play'
  | 'user'
  | 'menu';

const paths: Record<IconName, string> = {
  cursor: 'M5 3l12 8-5.5 1.5L9 18 5 3z',
  symbol: 'M4 6h4v4H4zM16 6h4v4h-4zM4 14h4v4H4zM16 14h4v4h-4zM8 8h8M8 16h8',
  wire: 'M3 17h6v-7h6v7h6M9 10V6h6v4',
  text: 'M5 6h14M12 6v12M8 18h8',
  rect: 'M4 6h16v12H4z',
  line: 'M4 20L20 4',
  circle: 'M12 21a9 9 0 100-18 9 9 0 000 18z',
  hand: 'M8 11V6a1.5 1.5 0 013 0v4M11 10V4.5a1.5 1.5 0 013 0V10M14 10V6a1.5 1.5 0 013 0v7c0 3.5-2.5 6-6 6h-1c-2 0-3.5-1-4.5-2.5L4 13a1.5 1.5 0 012.4-1.8L8 13',
  undo: 'M9 7L4 12l5 5M4 12h10a5 5 0 010 10h-2',
  redo: 'M15 7l5 5-5 5M20 12H10a5 5 0 000 10h2',
  grid: 'M4 4h16v16H4zM4 10h16M4 15h16M10 4v16M15 4v16',
  magnet: 'M6 4v9a6 6 0 0012 0V4h-4v9a2 2 0 01-4 0V4zM6 8h4M14 8h4',
  zoomIn: 'M11 18a7 7 0 100-14 7 7 0 000 14zM16 16l4.5 4.5M11 8v6M8 11h6',
  zoomOut: 'M11 18a7 7 0 100-14 7 7 0 000 14zM16 16l4.5 4.5M8 11h6',
  fit: 'M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5',
  trash: 'M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13M10 11v6M14 11v6',
  rotate: 'M20 11a8 8 0 10-2 6M20 5v6h-6',
  mirror: 'M12 3v18M8 6L4 12l4 6M16 6l4 6-4 6',
  copy: 'M8 8h11v11H8zM5 16H3V5h11v2',
  download: 'M12 3v12M7 11l5 5 5-5M4 20h16',
  upload: 'M12 16V4M7 9l5-5 5 5M4 20h16',
  plus: 'M12 5v14M5 12h14',
  check: 'M4 12l5 5L20 6',
  alert: 'M12 4l9 16H3L12 4zM12 10v5M12 17.5v.5',
  close: 'M6 6l12 12M18 6L6 18',
  search: 'M11 18a7 7 0 100-14 7 7 0 000 14zM16 16l4.5 4.5',
  chevronDown: 'M6 9l6 6 6-6',
  help: 'M9 9a3 3 0 115 2.2c-1 .8-2 1.5-2 3M12 18v.5M12 21a9 9 0 100-18 9 9 0 000 18z',
  file: 'M6 3h8l4 4v14H6zM14 3v5h5M9 13h6M9 17h6',
  image: 'M4 5h16v14H4zM4 16l5-5 4 4 2-2 5 5M9 9h.01',
  play: 'M8 5l11 7-11 7V5z',
  user: 'M12 12a4 4 0 100-8 4 4 0 000 8zM4 20c1.5-3.5 4.5-5 8-5s6.5 1.5 8 5',
  menu: 'M4 7h16M4 12h16M4 17h16'
};

export function Icon({
  name,
  size = 18,
  strokeWidth = 1.7,
  className
}: {
  name: IconName;
  size?: number;
  strokeWidth?: number;
  className?: string;
}) {
  return (
    <svg
      className={className}
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth={strokeWidth}
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d={paths[name]} />
    </svg>
  );
}
