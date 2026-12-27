const Paths = {
  dashboard: 'M4 4h7v9H4zM13 4h7v5h-7zM13 11h7v9h-7zM4 15h7v5H4z',
  assessment: 'M9 4h6v3H9zM9 5H6v15h12V5h-3M9 13l2 2 4-4',
  evidence: 'M7 3h7l4 4v14H7zM14 3v4h4M10 12h5M10 16h5',
  import: 'M12 4v11M8 11l4 4 4-4M5 19h14',
  risk: 'M12 4 3 19h18zM12 10v4M12 16.500v.5',
  action: 'M4 6h2M4 12h2M4 18h2M10 6h10M10 12h10M10 18h10',
  report: 'M5 20V9M11 20V4M17 20v-7M3 20h18',
  template: 'M4 4h16v5H4zM4 12h7v8H4zM14 12h6v8h-6z',
  settings: 'M4 7h9M17 7h3M4 17h3M11 17h9M15 5v4M9 15v4',
  building: 'M5 21V4h9v17M14 10h5v11M3 21h18M8 8h3M8 12h3M8 16h3',
  users: 'M9 11a3.500 3.500 0 1 0 0-7 3.500 3.500 0 0 0 0 7zM3 20c0-3.500 2.500-6 6-6s6 2.500 6 6M16 4.500a3.500 3.500 0 0 1 0 6M17.500 14.500c2 .8 3.500 2.800 3.500 5.500',
  user: 'M12 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 21c0-4 3.500-7 8-7s8 3 8 7',
  menu: 'M4 6h16M4 12h16M4 18h16',
  close: 'M6 6l12 12M18 6 6 18',
  plus: 'M12 5v14M5 12h14',
  search: 'M11 18a7 7 0 1 0 0-14 7 7 0 0 0 0 14zM16 16l4 4',
  sun: 'M12 16a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM12 2v2M12 20v2M4 12H2M22 12h-2M5 5l1.500 1.500M17.500 17.500 19 19M5 19l1.500-1.500M17.500 6.500 19 5',
  moon: 'M20 14.500A8 8 0 0 1 9.500 4 8 8 0 1 0 20 14.500z',
  check: 'M5 12.500l4.500 4.500L19 7.500',
  circle: 'M12 20a8 8 0 1 0 0-16 8 8 0 0 0 0 16z',
  low: 'M12 5v14M6 13l6 6 6-6',
  medium: 'M5 9h14M5 15h14',
  high: 'M12 19V5M6 11l6-6 6 6',
  critical: 'M8 3h8l5 5v8l-5 5H8l-5-5V8zM12 8v5M12 16v.5',
  chevron: 'M9 6l6 6-6 6',
  up: 'M7 14l5-5 5 5',
  down: 'M7 10l5 5 5-5',
  signout: 'M10 4H5v16h5M14 8l4 4-4 4M9 12h9',
  shield: 'M12 3 4 6v6c0 5 3.500 8 8 9.500 4.500-1.500 8-4.500 8-9.500V6zM8.500 12l2.500 2.500 4.500-5',
  file: 'M7 3h7l4 4v14H7zM14 3v4h4',
  calendar: 'M4 6h16v14H4zM4 10h16M8 3v4M16 3v4',
} as const;

export type IconName = keyof typeof Paths;

export function Icon({ name, size = 18 }: { name: IconName; size?: number }) {
  return (
    <svg className="icon" width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true" focusable="false">
      <path d={Paths[name]} />
    </svg>
  );
}
