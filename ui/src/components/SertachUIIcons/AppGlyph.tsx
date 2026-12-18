import type { AppGlyphId, IconStyleMode } from '../../bridge/types';

interface AppGlyphProps {
  glyphId: AppGlyphId | 'app-drawer';
  dayOfMonth?: number;
  iconDataUrl?: string;
  iconAccentHex?: string;
  iconFullBleed?: boolean;
  iconLightMono?: boolean;
  iconStyle?: IconStyleMode;
  alt?: string;
}

export function AppGlyph({
  glyphId,
  dayOfMonth = 14,
  iconDataUrl,
  iconAccentHex = '#3B82F6',
  iconFullBleed = false,
  iconLightMono = false,
  iconStyle = 'original',
  alt = '',
}: AppGlyphProps) {
  if (iconDataUrl) {
    // 1. Default: Pure frameless Windows icon with crisp dual-layer optical shadow
    if (iconStyle === 'original') {
      return (
        <span className="flex h-full w-full items-center justify-center p-[1px]">
          <img
            src={iconDataUrl}
            alt={alt}
            draggable={false}
            className="h-[35px] w-[35px] object-contain drop-shadow-[0_2px_5px_rgba(0,0,0,0.52)] drop-shadow-[0_0.5px_1.5px_rgba(0,0,0,0.36)]"
          />
        </span>
      );
    }

    // 2. Already solid square tile (e.g. UWP / solid square icon) -> crisp full-bleed squircle
    if (iconFullBleed) {
      return (
        <img
          src={iconDataUrl}
          alt={alt}
          draggable={false}
          className="h-full w-full rounded-[10.5px] object-cover"
        />
      );
    }

    // 3. Solid opaque Sertach UI Dark Tile (used when selected OR when icon is pure white monochrome)
    if (iconStyle === 'dark-tile' || iconLightMono) {
      return (
        <span
          className="flex h-full w-full items-center justify-center rounded-[10.5px] p-[5px]"
          style={{
            background: `linear-gradient(155deg, color-mix(in srgb, #2E374B 80%, ${iconAccentHex} 20%) 0%, color-mix(in srgb, #141925 84%, ${iconAccentHex} 16%) 100%)`,
          }}
        >
          <img
            src={iconDataUrl}
            alt={alt}
            draggable={false}
            className="h-full w-full object-contain drop-shadow-[0_1px_2px_rgba(0,0,0,0.4)]"
          />
        </span>
      );
    }

    // 4. Default: 100% opaque glossy Sertach UI luminous porcelain squircle tinted subtly with app brand hue
    return (
      <span
        className="flex h-full w-full items-center justify-center rounded-[10.5px] p-[5px]"
        style={{
          background: `linear-gradient(160deg, #FFFFFF 0%, color-mix(in srgb, #F2F6FC 80%, ${iconAccentHex} 20%) 100%)`,
        }}
      >
        <img
          src={iconDataUrl}
          alt={alt}
          draggable={false}
          className="h-full w-full object-contain drop-shadow-[0_1px_1.5px_rgba(15,23,42,0.18)]"
        />
      </span>
    );
  }

  switch (glyphId) {
    case 'app-drawer':
      return (
        <svg viewBox="0 0 32 32" className="h-full w-full p-[3px]" aria-hidden="true">
          <defs>
            <linearGradient id="start-pane-top-left" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stopColor="#77D9FE" />
              <stop offset="100%" stopColor="#61CCFD" />
            </linearGradient>
            <linearGradient id="start-pane-top-right" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stopColor="#51D4FF" />
              <stop offset="100%" stopColor="#3FC6FF" />
            </linearGradient>
            <linearGradient id="start-pane-bottom-left" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stopColor="#43CAFF" />
              <stop offset="100%" stopColor="#2FB9FF" />
            </linearGradient>
            <linearGradient id="start-pane-bottom-right" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stopColor="#2EB9FF" />
              <stop offset="100%" stopColor="#1AA9FF" />
            </linearGradient>
          </defs>
          <rect x="2" y="2" width="13" height="13" fill="url(#start-pane-top-left)" />
          <rect x="17" y="2" width="13" height="13" fill="url(#start-pane-top-right)" />
          <rect x="2" y="17" width="13" height="13" fill="url(#start-pane-bottom-left)" />
          <rect x="17" y="17" width="13" height="13" fill="url(#start-pane-bottom-right)" />
        </svg>
      );

    case 'files':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <defs>
            <linearGradient id="hg-files-bg" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stopColor="#FFCA42" />
              <stop offset="100%" stopColor="#EB9714" />
            </linearGradient>
            <linearGradient id="hg-files-front" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stopColor="#FFE17D" />
              <stop offset="100%" stopColor="#F5A623" />
            </linearGradient>
          </defs>
          <rect width="36" height="36" rx="9" fill="url(#hg-files-bg)" />
          <path
            d="M7 11.5C7 10.1 8.1 9 9.5 9H14.5L16.8 11.4H26.5C27.9 11.4 29 12.5 29 13.9V24.5C29 25.9 27.9 27 26.5 27H9.5C8.1 27 7 25.9 7 24.5V11.5Z"
            fill="#FFFFFF"
            fillOpacity="0.25"
          />
          <rect x="7" y="13.5" width="22" height="13.5" rx="2.6" fill="url(#hg-files-front)" />
          <rect x="10" y="16" width="16" height="1.6" rx="0.8" fill="#FFFFFF" fillOpacity="0.55" />
        </svg>
      );

    case 'browser':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <defs>
            <linearGradient id="hg-browser" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0%" stopColor="#3DA4FF" />
              <stop offset="100%" stopColor="#1464F6" />
            </linearGradient>
          </defs>
          <rect width="36" height="36" rx="9" fill="url(#hg-browser)" />
          <circle cx="18" cy="18" r="10.2" fill="none" stroke="#FFFFFF" strokeWidth="1.7" />
          <ellipse cx="18" cy="18" rx="4.8" ry="10.2" fill="none" stroke="#FFFFFF" strokeWidth="1.4" opacity="0.9" />
          <path d="M8.5 14.5H27.5M8.5 21.5H27.5" stroke="#FFFFFF" strokeWidth="1.35" opacity="0.88" />
        </svg>
      );

    case 'mail':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <defs>
            <linearGradient id="hg-mail" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0%" stopColor="#3B8BFF" />
              <stop offset="100%" stopColor="#1E5AEF" />
            </linearGradient>
          </defs>
          <rect width="36" height="36" rx="9" fill="url(#hg-mail)" />
          <rect x="7.5" y="11" width="21" height="14" rx="2.8" fill="#FFFFFF" />
          <path
            d="M8.8 12.6L18 19.3L27.2 12.6"
            fill="none"
            stroke="#246BFF"
            strokeWidth="1.8"
            strokeLinecap="round"
            strokeLinejoin="round"
          />
        </svg>
      );

    case 'gallery':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <rect width="36" height="36" rx="9" fill="#F8FAFC" />
          <g transform="translate(18 18)">
            <ellipse cx="0" cy="-6.2" rx="3.1" ry="5.2" fill="#FF5D5D" opacity="0.92" />
            <ellipse cx="5.4" cy="-3.1" rx="3.1" ry="5.2" transform="rotate(60 5.4 -3.1)" fill="#FF9F2E" opacity="0.92" />
            <ellipse cx="5.4" cy="3.1" rx="3.1" ry="5.2" transform="rotate(120 5.4 3.1)" fill="#F7CE2C" opacity="0.92" />
            <ellipse cx="0" cy="6.2" rx="3.1" ry="5.2" fill="#2CC96B" opacity="0.92" />
            <ellipse cx="-5.4" cy="3.1" rx="3.1" ry="5.2" transform="rotate(60 -5.4 3.1)" fill="#2998FF" opacity="0.92" />
            <ellipse cx="-5.4" cy="-3.1" rx="3.1" ry="5.2" transform="rotate(120 -5.4 -3.1)" fill="#7C5CFF" opacity="0.92" />
            <circle r="2.2" fill="#FFFFFF" />
          </g>
        </svg>
      );

    case 'messages':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <defs>
            <linearGradient id="hg-msg" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0%" stopColor="#3BE070" />
              <stop offset="100%" stopColor="#16B14B" />
            </linearGradient>
          </defs>
          <rect width="36" height="36" rx="9" fill="url(#hg-msg)" />
          <path
            d="M18 9.2C12.2 9.2 7.5 13.1 7.5 17.9C7.5 20.5 8.9 22.8 11.1 24.4L9.7 27.6L13.7 26.1C15 26.5 16.5 26.7 18 26.7C23.8 26.7 28.5 22.8 28.5 17.9C28.5 13.1 23.8 9.2 18 9.2Z"
            fill="#FFFFFF"
          />
          <circle cx="13.8" cy="18" r="1.4" fill="#18B850" />
          <circle cx="18" cy="18" r="1.4" fill="#18B850" />
          <circle cx="22.2" cy="18" r="1.4" fill="#18B850" />
        </svg>
      );

    case 'music':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <defs>
            <linearGradient id="hg-music" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0%" stopColor="#4F63FF" />
              <stop offset="100%" stopColor="#2635D4" />
            </linearGradient>
          </defs>
          <rect width="36" height="36" rx="9" fill="url(#hg-music)" />
          <path
            d="M24.2 10.2L15 12.1V22.4C14.3 21.9 13.4 21.6 12.5 21.6C10.5 21.6 9 23 9 24.7C9 26.4 10.5 27.7 12.5 27.7C14.5 27.7 16 26.3 16 24.5V15.3L23.2 13.8V20.5C22.5 20 21.6 19.7 20.7 19.7C18.7 19.7 17.2 21.1 17.2 22.8C17.2 24.5 18.7 25.8 20.7 25.8C22.7 25.8 24.2 24.4 24.2 22.6V10.2Z"
            fill="#FFFFFF"
          />
        </svg>
      );

    case 'notes':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <defs>
            <linearGradient id="hg-notes" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0%" stopColor="#FF6B57" />
              <stop offset="100%" stopColor="#DC363A" />
            </linearGradient>
          </defs>
          <rect width="36" height="36" rx="9" fill="url(#hg-notes)" />
          <path
            d="M10 11.2C12.7 10.5 15.8 11 18 12.6C20.2 11 23.3 10.5 26 11.2V24.6C23.3 23.8 20.2 24.2 18 25.8C15.8 24.2 12.7 23.8 10 24.6V11.2Z"
            fill="#FFFFFF"
          />
          <line x1="18" y1="12.6" x2="18" y2="25.6" stroke="#E04042" strokeWidth="1.3" />
        </svg>
      );

    case 'store':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <defs>
            <linearGradient id="hg-store" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0%" stopColor="#F2354C" />
              <stop offset="100%" stopColor="#C8162D" />
            </linearGradient>
          </defs>
          <rect width="36" height="36" rx="9" fill="url(#hg-store)" />
          <path
            d="M12.5 14.2C12.5 17.4 14.9 19.6 18 19.6C21.1 19.6 23.5 17.4 23.5 14.2"
            fill="none"
            stroke="#FFFFFF"
            strokeWidth="2.4"
            strokeLinecap="round"
          />
          <circle cx="12.5" cy="14" r="1.4" fill="#FFFFFF" />
          <circle cx="23.5" cy="14" r="1.4" fill="#FFFFFF" />
          <rect x="11.5" y="24.2" width="13" height="2" rx="1" fill="#FFFFFF" fillOpacity="0.85" />
        </svg>
      );

    case 'settings':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <defs>
            <linearGradient id="hg-settings" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0%" stopColor="#8592A8" />
              <stop offset="100%" stopColor="#525D70" />
            </linearGradient>
          </defs>
          <rect width="36" height="36" rx="9" fill="url(#hg-settings)" />
          <circle cx="18" cy="18" r="8.2" fill="none" stroke="#FFFFFF" strokeWidth="2.8" strokeDasharray="3.8 2.6" />
          <circle cx="18" cy="18" r="5.6" fill="none" stroke="#FFFFFF" strokeWidth="2.1" />
          <circle cx="18" cy="18" r="2.1" fill="#FFFFFF" />
        </svg>
      );

    case 'calendar':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <rect width="36" height="36" rx="9" fill="#FFFFFF" />
          <path d="M0 9C0 4 4 0 9 0H27C32 0 36 4 36 9V11.5H0V9Z" fill="#E63946" />
          <circle cx="11" cy="6" r="1.4" fill="#FFFFFF" opacity="0.9" />
          <circle cx="25" cy="6" r="1.4" fill="#FFFFFF" opacity="0.9" />
          <text
            x="18"
            y="26.5"
            textAnchor="middle"
            fill="#111827"
            fontSize="15"
            fontWeight="700"
            fontFamily="Inter, Segoe UI, sans-serif"
          >
            {dayOfMonth}
          </text>
        </svg>
      );

    case 'wps':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <rect width="36" height="36" rx="9" fill="#F8FAFC" />
          <path
            d="M8.5 11.5L13.2 24.5L18 15.8L22.8 24.5L27.5 11.5"
            fill="none"
            stroke="#E53935"
            strokeWidth="3.1"
            strokeLinecap="round"
            strokeLinejoin="round"
          />
        </svg>
      );

    case 'vscode':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <defs>
            <linearGradient id="hg-vscode" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0%" stopColor="#1E293B" />
              <stop offset="100%" stopColor="#0F172A" />
            </linearGradient>
          </defs>
          <rect width="36" height="36" rx="9" fill="url(#hg-vscode)" />
          <path
            d="M23.5 8.5L11.5 19.6L8.8 17.5L11.5 16.4L23.5 27.5L27.2 25.6V10.4L23.5 8.5Z"
            fill="#29A4FF"
          />
          <path d="M23.5 8.5L27.2 10.4V25.6L23.5 27.5V8.5Z" fill="#0B7AD9" />
        </svg>
      );

    case 'terminal':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <defs>
            <linearGradient id="hg-term" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0%" stopColor="#262B36" />
              <stop offset="100%" stopColor="#12151C" />
            </linearGradient>
          </defs>
          <rect width="36" height="36" rx="9" fill="url(#hg-term)" />
          <path
            d="M10.5 13.5L15.8 18L10.5 22.5"
            fill="none"
            stroke="#E2E8F0"
            strokeWidth="2.3"
            strokeLinecap="round"
            strokeLinejoin="round"
          />
          <line
            x1="18.2"
            y1="22.5"
            x2="25.5"
            y2="22.5"
            stroke="#38BDF8"
            strokeWidth="2.3"
            strokeLinecap="round"
          />
        </svg>
      );

    case 'spotify':
      return (
        <svg viewBox="0 0 36 36" className="h-full w-full" aria-hidden="true">
          <defs>
            <linearGradient id="hg-spot" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0%" stopColor="#22D36B" />
              <stop offset="100%" stopColor="#159A4B" />
            </linearGradient>
          </defs>
          <rect width="36" height="36" rx="9" fill="url(#hg-spot)" />
          <path
            d="M10.5 14.5C15.5 13 21.5 13.4 25.8 15.8M11.6 18.8C15.7 17.6 20.6 18 24.3 20M12.8 22.9C16.1 22 19.9 22.2 22.8 23.9"
            fill="none"
            stroke="#0A1E12"
            strokeWidth="2.1"
            strokeLinecap="round"
          />
        </svg>
      );
  }
}
