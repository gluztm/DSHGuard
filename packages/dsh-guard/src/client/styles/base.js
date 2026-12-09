export const CSS_BASE = `
  @keyframes dshg-spin { to { transform: rotate(360deg); } }
  @keyframes dshg-pulse { 0%, 100% { opacity: 1; } 50% { opacity: 0.4; } }

  .dshg-wrap {
    --dshg-bg: var(--dsw-alias-bg-container, transparent);
    --dshg-card: var(--dsw-alias-card-fill, var(--dsw-alias-bg-elevated, rgba(127, 127, 127, 0.06)));
    --dshg-card-hover: var(--dsw-alias-card-fill-hover, var(--dsw-alias-fill-secondary, rgba(127, 127, 127, 0.1)));
    --dshg-fill: var(--dsw-alias-fill-l1, var(--dsw-alias-fill-tertiary, rgba(127, 127, 127, 0.12)));
    --dshg-fill-subtle: var(--dsw-alias-bg-layer-2, var(--dsw-alias-fill-quaternary, rgba(127, 127, 127, 0.04)));
    --dshg-border: var(--dsw-alias-border-l1, var(--dsw-alias-border-secondary, rgba(127, 127, 127, 0.18)));
    --dshg-border-strong: var(--dsw-alias-border-l2, var(--dsw-alias-border-primary, rgba(127, 127, 127, 0.32)));
    --dshg-text: var(--dsw-alias-label-primary, var(--dsw-alias-text-primary, inherit));
    --dshg-text-2: var(--dsw-alias-label-secondary, var(--dsw-alias-text-secondary, rgba(127, 127, 127, 0.92)));
    --dshg-text-3: var(--dsw-alias-label-tertiary, var(--dsw-alias-text-tertiary, rgba(127, 127, 127, 0.7)));
    --dshg-accent: var(--dsw-alias-brand-primary, var(--dsw-alias-color-primary, #2563eb));
    --dshg-accent-soft: rgba(59, 130, 246, 0.11);
    --dshg-accent-border: rgba(59, 130, 246, 0.28);
    --dshg-ok-soft: rgba(16, 185, 129, 0.12);
    --dshg-ok-border: rgba(16, 185, 129, 0.28);
    --dshg-warn-soft: rgba(245, 158, 11, 0.12);
    --dshg-warn-border: rgba(245, 158, 11, 0.3);
    display: flex;
    flex-direction: column;
    gap: 11px;
    height: 100%;
    min-height: 0;
    padding: 12px 14px 16px;
    box-sizing: border-box;
    width: 100%;
    max-width: 100%;
    min-width: 0;
    flex: 1 1 auto;
    align-self: stretch;
    overflow-y: auto;
    overflow-x: hidden;
    background: var(--dshg-bg);
    color: var(--dshg-text);
    font-family: inherit;
    font-size: 13px;
    line-height: 1.45;
  }
  .dshg-wrap[data-variant="main"] {
    width: min(960px, 100vw);
    max-width: 100%;
    margin: 0 auto;
    padding: 22px 26px 32px;
  }
  .dshg-tab-body {
    display: flex;
    flex-direction: column;
    gap: 10px;
    min-width: 0;
  }
  .dshg-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px 10px;
    flex-wrap: wrap;
  }
  .dshg-brand {
    display: flex;
    align-items: center;
    gap: 9px;
    min-width: 0;
    flex: 1 1 175px;
  }
  .dshg-logo {
    width: 30px;
    height: 30px;
    border-radius: 9px;
    display: flex;
    align-items: center;
    justify-content: center;
    background: linear-gradient(135deg, var(--dshg-accent), #6366f1);
    color: #ffffff;
    flex-shrink: 0;
    box-shadow: 0 2px 7px rgba(59, 130, 246, 0.24);
  }
  .dshg-title-box {
    display: flex;
    flex-direction: column;
    min-width: 0;
  }
  .dshg-title-row {
    display: flex;
    align-items: center;
    gap: 6px;
  }
  .dshg-title {
    font-size: 14px;
    font-weight: 650;
    letter-spacing: -0.01em;
    white-space: nowrap;
  }
  .dshg-ver {
    font-size: 10.5px;
    font-weight: 500;
    padding: 1px 6px;
    border-radius: 99px;
    background: var(--dshg-fill);
    color: var(--dshg-text-2);
    border: 1px solid var(--dshg-border);
  }
  .dshg-sub {
    font-size: 11px;
    color: var(--dshg-text-3);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .dshg-actions {
    display: flex;
    align-items: center;
    gap: 6px;
    flex-wrap: wrap;
    min-width: 0;
    max-width: 100%;
  }
  .dshg-btn {
    appearance: none;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    gap: 5px;
    height: 28px;
    padding: 0 10px;
    border-radius: 8px;
    border: 1px solid var(--dshg-border);
    background: var(--dshg-card);
    color: var(--dshg-text);
    font-family: inherit;
    font-size: 11.5px;
    font-weight: 500;
    cursor: pointer;
    transition: background 0.15s ease, border-color 0.15s ease, opacity 0.15s ease;
    text-decoration: none;
    box-sizing: border-box;
    white-space: nowrap;
  }
  .dshg-btn:hover:not(:disabled) {
    background: var(--dshg-card-hover);
    border-color: var(--dshg-border-strong);
  }
  .dshg-btn:disabled {
    opacity: 0.52;
    cursor: default;
  }
  .dshg-btn-icon {
    width: 28px;
    padding: 0;
  }
  .dshg-btn-primary {
    background: var(--dshg-accent);
    border-color: transparent;
    color: #ffffff;
    font-weight: 600;
  }
  .dshg-btn-primary:hover:not(:disabled) {
    background: var(--dshg-accent);
    border-color: transparent;
    opacity: 0.92;
  }
  .dshg-btn-sm {
    height: 24px;
    padding: 0 8px;
    font-size: 11px;
    border-radius: 6px;
  }
  .dshg-spin {
    animation: dshg-spin 0.9s linear infinite;
  }
  .dshg-badge {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    padding: 2px 8px;
    border-radius: 99px;
    font-size: 11px;
    font-weight: 500;
    border: 1px solid transparent;
    width: fit-content;
    white-space: nowrap;
    flex-shrink: 0;
  }
  .dshg-dot {
    width: 6px;
    height: 6px;
    border-radius: 50%;
    background: currentColor;
    animation: dshg-pulse 2.2s ease-in-out infinite;
  }
  .dshg-badge[data-tone="ok"] {
    background: var(--dshg-ok-soft);
    border-color: var(--dshg-ok-border);
    color: #10b981;
  }
  .dshg-badge[data-tone="warn"] {
    background: var(--dshg-warn-soft);
    border-color: var(--dshg-warn-border);
    color: #d97706;
  }
  .dshg-badge[data-tone="blue"] {
    background: var(--dshg-accent-soft);
    border-color: var(--dshg-accent-border);
    color: #3b82f6;
  }
  .dshg-badge[data-tone="muted"] {
    background: var(--dshg-fill);
    border-color: var(--dshg-border);
    color: var(--dshg-text-2);
  }
  .dshg-kpi-strip {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 6px;
  }
  .dshg-wrap[data-variant="main"] .dshg-kpi-strip {
    grid-template-columns: repeat(4, minmax(0, 1fr));
  }
  .dshg-kpi {
    border: 1px solid var(--dshg-border);
    background: var(--dshg-card);
    border-radius: 10px;
    padding: 8px 10px;
    display: flex;
    flex-direction: column;
    gap: 2px;
    text-align: left;
    cursor: pointer;
    color: inherit;
    transition: border-color 0.15s ease, background 0.15s ease;
  }
  .dshg-kpi:hover {
    background: var(--dshg-card-hover);
    border-color: var(--dshg-border-strong);
  }
  .dshg-kpi[data-active="true"] {
    border-color: var(--dshg-accent-border);
    background: var(--dshg-accent-soft);
  }
  .dshg-kpi-label {
    font-size: 11px;
    color: var(--dshg-text-3);
  }
  .dshg-kpi-val {
    font-size: 14.5px;
    font-weight: 650;
    letter-spacing: -0.02em;
  }
  .dshg-seg {
    display: grid;
    grid-template-columns: repeat(7, minmax(0, 1fr));
    gap: 2px;
    padding: 3px;
    border-radius: 10px;
    background: var(--dshg-fill-subtle);
    border: 1px solid var(--dshg-border);
  }
  @media (max-width: 420px) {
    .dshg-seg .dshg-seg-btn {
      font-size: 10.5px;
      padding: 5px 1px;
    }
  }
  .dshg-select option {
    background: var(--dshg-bg, #1c2230);
    color: var(--dshg-text, #f3f4f6);
  }
  .dshg-seg-btn {
    appearance: none;
    border: none;
    background: transparent;
    color: var(--dshg-text-2);
    font-family: inherit;
    font-size: 11px;
    font-weight: 500;
    padding: 5px 2px;
    border-radius: 7px;
    cursor: pointer;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    gap: 4px;
    transition: background 0.15s ease, color 0.15s ease;
  }
  .dshg-seg-btn[data-active="true"] {
    background: var(--dshg-card-hover);
    color: var(--dshg-text);
    font-weight: 600;
  }
  .dshg-card {
    border: 1px solid var(--dshg-border);
    background: var(--dshg-card);
    border-radius: 11px;
    padding: 11px 12px;
    display: flex;
    flex-direction: column;
    gap: 9px;
  }
  .dshg-sec-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 6px 8px;
    font-size: 12px;
    font-weight: 600;
    color: var(--dshg-text);
  }
  .dshg-sec-sub {
    font-size: 11px;
    color: var(--dshg-text-2);
    line-height: 1.45;
  }
  .dshg-profile-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(145px, 1fr));
    gap: 7px;
  }
  .dshg-subcard {
    border: 1px solid var(--dshg-border);
    border-radius: 9px;
    padding: 9px 10px;
    display: flex;
    flex-direction: column;
    gap: 5px;
    background: var(--dshg-fill-subtle);
  }
  .dshg-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
    font-size: 11.5px;
  }
  .dshg-toolbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    flex-wrap: wrap;
  }
  .dshg-search-wrap {
    position: relative;
    flex: 1 1 160px;
    min-width: 140px;
  }
  .dshg-search-ico {
    position: absolute;
    left: 9px;
    top: 50%;
    transform: translateY(-50%);
    color: var(--dshg-text-3);
    pointer-events: none;
  }
  .dshg-input {
    width: 100%;
    height: 29px;
    box-sizing: border-box;
    border-radius: 8px;
    border: 1px solid var(--dshg-border);
    background: var(--dshg-fill-subtle);
    color: var(--dshg-text);
    font-family: inherit;
    font-size: 11.5px;
    padding: 0 9px;
    outline: none;
    transition: border-color 0.15s ease, background 0.15s ease;
  }
  .dshg-input.with-ico {
    padding-left: 28px;
  }
  .dshg-input:focus {
    border-color: var(--dshg-accent);
    background: var(--dshg-card);
  }
  .dshg-list {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .dshg-item {
    border: 1px solid var(--dshg-border);
    background: var(--dshg-fill-subtle);
    border-radius: 9px;
    padding: 8px 10px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .dshg-item-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }
  .dshg-scene-row {
    display: flex;
    flex-direction: column;
    align-items: stretch;
    gap: 8px;
  }
  .dshg-wrap[data-variant="main"] .dshg-scene-row {
    flex-direction: row;
    align-items: center;
    justify-content: space-between;
  }
  .dshg-item-main {
    min-width: 0;
    flex: 1;
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .dshg-item-title {
    display: flex;
    align-items: center;
    gap: 6px;
    flex-wrap: wrap;
    font-size: 12px;
    font-weight: 600;
    overflow-wrap: anywhere;
  }
  .dshg-mono {
    font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
    font-size: 11px;
    overflow-wrap: anywhere;
    word-break: normal;
    color: var(--dshg-text-2);
  }
  .dshg-nowrap {
    white-space: nowrap;
    flex-shrink: 0;
  }
  .dshg-switch {
    position: relative;
    width: 34px;
    height: 19px;
    border-radius: 99px;
    border: 1px solid var(--dshg-border-strong);
    background: var(--dshg-fill);
    cursor: pointer;
    padding: 0;
    flex-shrink: 0;
    transition: background 0.16s ease, border-color 0.16s ease;
  }
  .dshg-switch[data-on="true"] {
    background: #10b981;
    border-color: #10b981;
  }
  .dshg-switch:disabled {
    opacity: 0.45;
    cursor: default;
  }
  .dshg-switch-thumb {
    position: absolute;
    top: 2px;
    left: 2px;
    width: 13px;
    height: 13px;
    border-radius: 50%;
    background: #ffffff;
    box-shadow: 0 1px 2px rgba(0, 0, 0, 0.22);
    transition: transform 0.16s ease;
  }
  .dshg-switch[data-on="true"] .dshg-switch-thumb {
    transform: translateX(15px);
  }
  .dshg-drawer {
    border-top: 1px solid var(--dshg-border);
    padding-top: 8px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .dshg-drawer-row {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
    align-items: center;
  }
  .dshg-drawer-row .dshg-input {
    flex: 1 1 180px;
    min-width: 0;
  }
  .dshg-chk-grid {
    display: flex;
    flex-wrap: wrap;
    gap: 6px 12px;
  }
  .dshg-pills {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }
  .dshg-pill {
    font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
    font-size: 10.5px;
    padding: 1.5px 6px;
    border-radius: 5px;
    border: 1px solid var(--dshg-border);
    background: var(--dshg-fill);
    color: var(--dshg-text-2);
    overflow-wrap: anywhere;
    word-break: normal;
  }
  .dshg-boundary {
    border: 1px solid var(--dshg-border);
    border-radius: 10px;
    background: var(--dshg-fill-subtle);
    overflow: hidden;
  }
  .dshg-boundary > summary {
    list-style: none;
    cursor: pointer;
    padding: 8px 11px;
    font-size: 11px;
    font-weight: 500;
    color: var(--dshg-text-2);
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    user-select: none;
  }
  .dshg-boundary > summary::-webkit-details-marker {
    display: none;
  }
  .dshg-boundary[open] > summary {
    border-bottom: 1px solid var(--dshg-border);
    color: var(--dshg-text);
  }
  .dshg-boundary-body {
    padding: 9px 11px;
    display: flex;
    flex-direction: column;
    gap: 6px;
    font-size: 11px;
    line-height: 1.5;
    color: var(--dshg-text-2);
  }
  .dshg-boundary-links {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    margin-top: 2px;
  }
  .dshg-boundary-links a {
    font-size: 11px;
    color: var(--dshg-accent);
    text-decoration: none;
    font-weight: 500;
  }
  .dshg-boundary-links a:hover {
    text-decoration: underline;
  }
  .dshg-track-dot {
    width: 7px;
    height: 7px;
    border-radius: 50%;
    flex-shrink: 0;
  }
  .dshg-bar-track {
    width: 100%;
    height: 6px;
    border-radius: 99px;
    background: var(--dshg-fill);
    overflow: hidden;
  }
  .dshg-bar-fill {
    height: 100%;
    border-radius: 99px;
    background: var(--dshg-accent);
    transition: width 0.2s ease;
  }
  .dshg-bar-fill[data-tone="safe"] {
    background: #10b981;
  }
  .dshg-bar-fill[data-tone="caution"] {
    background: #f59e0b;
  }
  .dshg-preview-box {
    border: 1px solid var(--dshg-accent-border);
    background: var(--dshg-accent-soft);
    border-radius: 9px;
    padding: 9px 10px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .dshg-chk-label {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    font-size: 11px;
    color: var(--dshg-text-2);
    cursor: pointer;
    user-select: none;
  }
  .dshg-empty {
    border: 1px dashed var(--dshg-border-strong);
    border-radius: 10px;
    padding: 15px 12px;
    display: flex;
    flex-direction: column;
    align-items: center;
    text-align: center;
    gap: 6px;
    color: var(--dshg-text-2);
  }
  .dshg-textarea {
    width: 100%;
    min-height: 92px;
    box-sizing: border-box;
    border-radius: 8px;
    border: 1px solid var(--dshg-border);
    background: var(--dshg-fill-subtle);
    color: var(--dshg-text);
    font-family: ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace;
    font-size: 11px;
    padding: 7px 9px;
    resize: vertical;
    outline: none;
  }
  .dshg-textarea:focus {
    border-color: var(--dshg-accent);
    background: var(--dshg-card);
  }
  .dshg-toast-sticky {
    position: sticky;
    top: 0;
    z-index: 25;
    display: flex;
    flex-direction: column;
    align-items: stretch;
    gap: 6px;
    background: var(--dsw-alias-bg-container, Canvas);
    border-radius: 9px;
    box-shadow: 0 4px 14px rgba(0, 0, 0, 0.16);
  }
  .dshg-notice {
    padding: 8px 10px;
    border-radius: 9px;
    font-size: 11.5px;
    border: 1px solid var(--dshg-accent-border);
    background: var(--dshg-accent-soft);
    color: var(--dshg-text);
  }
  .dshg-error {
    padding: 8px 10px;
    border-radius: 9px;
    font-size: 11.5px;
    border: 1px solid rgba(239, 68, 68, 0.45);
    background: rgba(239, 68, 68, 0.14);
    color: #ef4444;
  }
  .dshg-inline-feedback {
    padding: 6px 8px;
    border-radius: 7px;
    font-size: 11px;
    line-height: 1.4;
  }
  .dshg-inline-feedback[data-tone="ok"] {
    border: 1px solid var(--dshg-ok-border);
    background: var(--dshg-ok-soft);
    color: #10b981;
  }
  .dshg-inline-feedback[data-tone="err"] {
    border: 1px solid rgba(239, 68, 68, 0.4);
    background: rgba(239, 68, 68, 0.12);
    color: #ef4444;
  }
  .dshg-footer {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 2px 4px 4px;
    font-size: 11px;
    color: var(--dshg-text-3);
  }
  .dshg-footer a {
    color: var(--dshg-text-2);
    text-decoration: none;
  }
  .dshg-footer a:hover {
    color: var(--dshg-text);
    text-decoration: underline;
  }
`
