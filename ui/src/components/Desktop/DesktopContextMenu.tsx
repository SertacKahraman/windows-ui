import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { motion } from 'framer-motion';
import {
  AppWindow,
  Archive,
  ArrowDownAZ,
  Check,
  ChevronRight,
  ClipboardPaste,
  Copy,
  FileEdit,
  FolderOpen,
  FolderPlus,
  LayoutGrid,
  Link2,
  Monitor,
  Palette,
  Pencil,
  Pin,
  RefreshCw,
  Scissors,
  Send,
  Share2,
  Shield,
  SlidersHorizontal,
  Terminal,
  Trash2,
  Undo2,
} from 'lucide-react';
import type { ShellMenuItem, ShellMenuSession } from '../../bridge/types';

interface DesktopContextMenuProps {
  session: ShellMenuSession;
  isLight: boolean;
  inverted?: boolean;
  onExpandSubmenu: (sessionId: number, submenuKey: string) => void;
  onInvoke: (sessionId: number, cmdId: number) => void;
  onClose: () => void;
}

function isDangerItem(item: ShellMenuItem): boolean {
  const v = (item.verb ?? '').toLowerCase();
  if (v === 'delete' || v === 'empty') return true;
  const lbl = item.label.toLowerCase();
  return lbl === 'delete' || lbl === 'sil' || lbl.includes('empty recycle bin') || lbl.includes('geri dönüşüm kutusunu boşalt');
}

function FallbackMenuIcon({ item, isDanger }: { item: ShellMenuItem; isDanger: boolean }) {
  const cls = `h-3.5 w-3.5 shrink-0 ${isDanger ? '' : 'opacity-80'}`;
  const v = (item.verb ?? '').toLowerCase();
  const l = item.label.toLowerCase();

  if (v === 'view' || v === 'view-icons' || v === 'view-widgets' || l === 'görünüm') {
    return <LayoutGrid className={cls} aria-hidden="true" />;
  }
  if (v === 'sort' || l.startsWith('sıralama')) {
    return <ArrowDownAZ className={cls} aria-hidden="true" />;
  }
  if (v === 'refresh' || l === 'yenile') {
    return <RefreshCw className={cls} aria-hidden="true" />;
  }
  if (v === 'delete' || v === 'empty' || l === 'sil' || l.includes('boşalt')) {
    return <Trash2 className={cls} aria-hidden="true" />;
  }
  if (v === 'cut' || l === 'kes') {
    return <Scissors className={cls} aria-hidden="true" />;
  }
  if (v === 'copy' || l.startsWith('kopyala') || l.includes('yol olarak kopyala')) {
    return <Copy className={cls} aria-hidden="true" />;
  }
  if (v === 'paste' || v === 'pastelink' || l.startsWith('yapıştır') || l.startsWith('kısayol yapıştır')) {
    return <ClipboardPaste className={cls} aria-hidden="true" />;
  }
  if (v === 'rename' || l.includes('yeniden adlandır')) {
    return <Pencil className={cls} aria-hidden="true" />;
  }
  if (v === 'properties' || l === 'özellikler') {
    return <SlidersHorizontal className={cls} aria-hidden="true" />;
  }
  if (v === 'runas' || l.includes('yönetici')) {
    return <Shield className={cls} aria-hidden="true" />;
  }
  if (v === 'open' || l === 'aç' || l.startsWith('yeni pencerede aç')) {
    return <FolderOpen className={cls} aria-hidden="true" />;
  }
  if (v === 'edit' || l.startsWith('düzenle')) {
    return <FileEdit className={cls} aria-hidden="true" />;
  }
  if (v === 'link' || l.includes('kısayol oluştur')) {
    return <Link2 className={cls} aria-hidden="true" />;
  }
  if (l === 'yeni' || l === 'new') {
    return <FolderPlus className={cls} aria-hidden="true" />;
  }
  if (l.startsWith('birlikte aç') || l.startsWith('open with')) {
    return <AppWindow className={cls} aria-hidden="true" />;
  }
  if (l === 'gönder' || l === 'send to') {
    return <Send className={cls} aria-hidden="true" />;
  }
  if (l.includes('görüntü ayar') || l.includes('display')) {
    return <Monitor className={cls} aria-hidden="true" />;
  }
  if (l.includes('kişiselleştir') || l.includes('personalize')) {
    return <Palette className={cls} aria-hidden="true" />;
  }
  if (l.includes('terminal') || l.includes('powershell') || l.includes('komut')) {
    return <Terminal className={cls} aria-hidden="true" />;
  }
  if (v.includes('pin') || l.includes('sabitle')) {
    return <Pin className={cls} aria-hidden="true" />;
  }
  if (l.includes('paylaş') || l.includes('share')) {
    return <Share2 className={cls} aria-hidden="true" />;
  }
  if (l.startsWith('geri al') || l.startsWith('undo')) {
    return <Undo2 className={cls} aria-hidden="true" />;
  }
  if (l.includes('arşiv') || l.includes('ayıkla') || l.includes('zip') || l.includes('rar')) {
    return <Archive className={cls} aria-hidden="true" />;
  }

  return null;
}

interface MenuPanelProps {
  items: ShellMenuItem[];
  title?: string | null;
  anchorX: number;
  anchorY: number;
  parentRect?: { left: number; right: number; top: number } | null;
  sessionId: number;
  isLight: boolean;
  inverted: boolean;
  depth: number;
  onExpandSubmenu: (sessionId: number, submenuKey: string) => void;
  onInvoke: (sessionId: number, cmdId: number) => void;
  onClose: () => void;
}

function MenuPanel({
  items,
  title,
  anchorX,
  anchorY,
  parentRect,
  sessionId,
  isLight,
  inverted,
  depth,
  onExpandSubmenu,
  onInvoke,
  onClose,
}: MenuPanelProps) {
  const panelRef = useRef<HTMLDivElement>(null);
  const closeSubTimerRef = useRef<number | null>(null);
  const [pos, setPos] = useState<{ left: number; top: number }>({
    left: anchorX,
    top: anchorY,
  });
  const [openSub, setOpenSub] = useState<{
    key: string;
    rowRect: { left: number; right: number; top: number };
  } | null>(null);

  useEffect(() => {
    return () => {
      if (closeSubTimerRef.current !== null) {
        window.clearTimeout(closeSubTimerRef.current);
      }
    };
  }, []);

  const padX = 12;
  const padTop = inverted ? 62 : 12;
  const padBottom = inverted ? 16 : 64;

  useLayoutEffect(() => {
    const el = panelRef.current;
    if (!el) return;
    // Use unscaled offsetWidth/offsetHeight (getBoundingClientRect is shrunk by initial scale:0.96,
    // which previously caused tall folder menus to sit ~25px too low and clip "Özellikler"!)
    const menuW = el.offsetWidth;
    const menuH = el.offsetHeight;
    const vw = window.innerWidth;
    const vh = window.innerHeight;

    let nextLeft: number;
    let nextTop: number;

    if (parentRect) {
      // Submenu: try opening to the right of parent menu; flip left if overflow
      const fitsRight = parentRect.right + menuW + padX <= vw;
      nextLeft = fitsRight
        ? parentRect.right - 2
        : Math.max(padX, parentRect.left - menuW + 2);
      nextTop = Math.min(
        Math.max(padTop, parentRect.top - 5),
        Math.max(padTop, vh - menuH - padBottom)
      );
    } else {
      nextLeft = Math.min(Math.max(padX, anchorX), Math.max(padX, vw - menuW - padX));
      nextTop = Math.min(Math.max(padTop, anchorY), Math.max(padTop, vh - menuH - padBottom));
    }

    setPos({ left: nextLeft, top: nextTop });
  }, [anchorX, anchorY, parentRect, items.length, padTop, padBottom]);

  const cancelPendingClose = () => {
    if (closeSubTimerRef.current !== null) {
      window.clearTimeout(closeSubTimerRef.current);
      closeSubTimerRef.current = null;
    }
  };

  const scheduleCloseSubmenu = () => {
    cancelPendingClose();
    closeSubTimerRef.current = window.setTimeout(() => {
      setOpenSub(null);
      closeSubTimerRef.current = null;
    }, 110);
  };

  const activeSubItem = openSub
    ? items.find((i) => i.kind === 'submenu' && i.submenuKey === openSub.key) ?? null
    : null;

  const surfaceCls = isLight ? 'sertachui-popover-light' : 'sertachui-popover-dark';
  const hoverRowCls = isLight ? 'hover:bg-black/[0.055]' : 'hover:bg-white/[0.075]';
  const activeSubRowCls = isLight ? 'bg-black/[0.065]' : 'bg-white/[0.085]';
  const dividerCls = isLight ? 'bg-black/[0.08]' : 'bg-white/[0.085]';
  const mutedTextCls = isLight ? 'text-black/52' : 'text-white/52';

  return (
    <>
      <motion.div
        ref={panelRef}
        role="menu"
        initial={{ opacity: 0, scale: 0.96, y: depth === 0 ? 4 : 0 }}
        animate={{ opacity: 1, scale: 1, y: 0 }}
        exit={{ opacity: 0, scale: 0.97 }}
        transition={{ duration: 0.11, ease: 'easeOut' }}
        style={{
          left: pos.left,
          top: pos.top,
          maxHeight: `calc(100vh - ${padTop + padBottom}px)`,
          zIndex: 40 + depth * 2,
        }}
        onPointerDown={(e) => e.stopPropagation()}
        onContextMenu={(e) => {
          e.preventDefault();
          e.stopPropagation();
        }}
        onMouseEnter={cancelPendingClose}
        className={`${surfaceCls} fixed min-w-[236px] max-w-[310px] overflow-y-auto rounded-[12px] p-1.5 text-[12.5px] leading-snug select-none`}
      >
        {title && (
          <>
            <div className={`truncate px-2.5 py-1 text-[11px] font-semibold ${mutedTextCls}`}>
              {title}
            </div>
            <div className={`mx-1.5 my-1 h-px ${dividerCls}`} />
          </>
        )}

        {items.length === 0 ? (
          <div className={`px-3 py-1.5 text-[12px] ${mutedTextCls}`}>Yükleniyor...</div>
        ) : (
          items.map((item, idx) => {
            if (item.kind === 'separator') {
              return <div key={`sep-${idx}`} className={`mx-1.5 my-1 h-px ${dividerCls}`} />;
            }

            const isSub = item.kind === 'submenu' && Boolean(item.submenuKey);
            const isDanger = !item.disabled && isDangerItem(item);
            const isOpenHere = isSub && openSub?.key === item.submenuKey;

            const rowToneCls = item.disabled
              ? 'opacity-40 cursor-default'
              : isDanger
                ? isLight
                  ? 'text-rose-600 hover:bg-rose-500/10'
                  : 'text-rose-400 hover:bg-rose-500/14'
                : isOpenHere
                  ? activeSubRowCls
                  : hoverRowCls;

            return (
              <button
                key={`${item.id}-${item.submenuKey ?? idx}-${item.label}`}
                type="button"
                role="menuitem"
                disabled={item.disabled}
                onMouseEnter={(e) => {
                  if (item.disabled) return;
                  if (isSub && item.submenuKey) {
                    cancelPendingClose();
                    const rowRect = e.currentTarget.getBoundingClientRect();
                    const pRect = panelRef.current?.getBoundingClientRect();
                    setOpenSub({
                      key: item.submenuKey,
                      rowRect: {
                        left: pRect?.left ?? rowRect.left,
                        right: pRect?.right ?? rowRect.right,
                        top: rowRect.top,
                      },
                    });
                    if (item.children == null) {
                      onExpandSubmenu(sessionId, item.submenuKey);
                    }
                  } else {
                    scheduleCloseSubmenu();
                  }
                }}
                onClick={() => {
                  if (item.disabled || isSub) return;
                  onInvoke(sessionId, item.id);
                }}
                className={`flex w-full items-center gap-2.5 rounded-[7px] px-2.5 py-[6px] text-left transition-colors duration-75 ${rowToneCls}`}
              >
                <span className="flex h-4 w-4 shrink-0 items-center justify-center">
                  {item.checked ? (
                    <Check
                      className={`h-3.5 w-3.5 ${isLight ? 'text-sky-600' : 'text-sky-400'}`}
                      aria-hidden="true"
                    />
                  ) : item.iconDataUrl ? (
                    <img
                      src={item.iconDataUrl}
                      alt=""
                      draggable={false}
                      className="h-4 w-4 object-contain"
                    />
                  ) : (
                    <FallbackMenuIcon item={item} isDanger={isDanger} />
                  )}
                </span>

                <span
                  className={`min-w-0 flex-1 truncate ${item.isDefault ? 'font-semibold' : 'font-normal'}`}
                >
                  {item.label}
                </span>

                {item.shortcut && !isSub && (
                  <span className={`ml-2 shrink-0 text-[11px] ${mutedTextCls}`}>
                    {item.shortcut}
                  </span>
                )}

                {isSub && (
                  <ChevronRight
                    className={`ml-1 h-3.5 w-3.5 shrink-0 ${mutedTextCls}`}
                    aria-hidden="true"
                  />
                )}
              </button>
            );
          })
        )}
      </motion.div>

      {openSub && activeSubItem && depth < 3 && (
        <div onMouseEnter={cancelPendingClose}>
          <MenuPanel
            items={activeSubItem.children ?? []}
            anchorX={openSub.rowRect.right}
            anchorY={openSub.rowRect.top}
            parentRect={openSub.rowRect}
            sessionId={sessionId}
            isLight={isLight}
            inverted={inverted}
            depth={depth + 1}
            onExpandSubmenu={onExpandSubmenu}
            onInvoke={onInvoke}
            onClose={onClose}
          />
        </div>
      )}
    </>
  );
}

export function DesktopContextMenu({
  session,
  isLight,
  inverted = false,
  onExpandSubmenu,
  onInvoke,
  onClose,
}: DesktopContextMenuProps) {
  return (
    <MenuPanel
      items={session.items}
      title={session.title}
      anchorX={session.x}
      anchorY={session.y}
      sessionId={session.sessionId}
      isLight={isLight}
      inverted={inverted}
      depth={0}
      onExpandSubmenu={onExpandSubmenu}
      onInvoke={onInvoke}
      onClose={onClose}
    />
  );
}
