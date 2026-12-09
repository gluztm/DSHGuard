export const CSS_USAGE = `
  .dshg-usage-grid6 {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 7px;
  }
  .dshg-wrap[data-variant="main"] .dshg-usage-grid6 {
    grid-template-columns: repeat(3, minmax(0, 1fr));
  }
  .dshg-usage-kpi {
    border: 1px solid var(--dshg-border);
    background: var(--dshg-card);
    border-radius: 10px;
    padding: 9px 11px;
    display: flex;
    flex-direction: column;
    gap: 3px;
    min-width: 0;
  }
  .dshg-usage-kpi-label {
    font-size: 11px;
    color: var(--dshg-text-3);
  }
  .dshg-usage-kpi-val {
    font-size: 17px;
    font-weight: 700;
    letter-spacing: -0.02em;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .dshg-usage-kpi-sub {
    font-size: 10.5px;
    color: var(--dshg-text-3);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .dshg-usage-grid4 {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 7px;
  }
  .dshg-wrap[data-variant="main"] .dshg-usage-grid4 {
    grid-template-columns: repeat(4, minmax(0, 1fr));
  }
  .dshg-cost-kpi {
    appearance: none;
    border: 1px solid var(--dshg-border);
    border-bottom: 2px solid transparent;
    background: var(--dshg-card);
    border-radius: 10px;
    padding: 9px 11px;
    display: flex;
    flex-direction: column;
    gap: 3px;
    text-align: left;
    cursor: pointer;
    color: inherit;
    transition: background 0.15s ease, border-color 0.15s ease;
  }
  .dshg-cost-kpi:hover {
    background: var(--dshg-card-hover);
  }
  .dshg-cost-kpi[data-active="true"] {
    border-color: var(--dshg-accent-border);
    border-bottom: 2px solid var(--dshg-accent);
    background: var(--dshg-accent-soft);
  }
  .dshg-dist-controls {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
    margin-bottom: 4px;
  }
  .dshg-dist-plot {
    display: flex;
    align-items: flex-end;
    gap: 8px;
    height: 152px;
    padding: 8px 4px 2px;
  }
  .dshg-dist-bars {
    flex: 1 1 auto;
    display: flex;
    align-items: flex-end;
    gap: 2px;
    height: 126px;
    border-bottom: 1px solid var(--dshg-border);
    padding-bottom: 2px;
    overflow: hidden;
  }
  .dshg-dist-col {
    flex: 1 1 0;
    min-width: 4px;
    height: 100%;
    display: flex;
    flex-direction: column;
    justify-content: flex-end;
    align-items: center;
    cursor: pointer;
    background: transparent;
    border: none;
    padding: 0;
    outline: none;
  }
  .dshg-dist-bar {
    width: 100%;
    max-width: 26px;
    border-radius: 4px 4px 1px 1px;
    background: linear-gradient(180deg, #38bdf8 0%, #0284c7 100%);
    transition: opacity 0.14s ease, transform 0.14s ease, box-shadow 0.14s ease;
    min-height: 2px;
  }
  .dshg-dist-bar[data-metric="cost"] {
    background: linear-gradient(180deg, #34d399 0%, #059669 100%);
  }
  .dshg-dist-bar[data-metric="requests"] {
    background: linear-gradient(180deg, #818cf8 0%, #4f46e5 100%);
  }
  .dshg-dist-bar[data-empty="true"] {
    background: var(--dshg-fill);
    border: 1px solid var(--dshg-border);
    opacity: 0.45;
    min-height: 3px;
  }
  .dshg-dist-bars:hover .dshg-dist-col:not(:hover):not([data-selected="true"]) .dshg-dist-bar:not([data-empty="true"]),
  .dshg-dist-bars[data-has-selected="true"]:not(:hover) .dshg-dist-col:not([data-selected="true"]) .dshg-dist-bar:not([data-empty="true"]) {
    opacity: 0.38;
  }
  .dshg-dist-col:hover .dshg-dist-bar,
  .dshg-dist-col[data-selected="true"] .dshg-dist-bar {
    opacity: 1;
    transform: translateY(-2px);
    box-shadow: 0 0 0 1.5px var(--dshg-text), 0 4px 10px rgba(56, 189, 248, 0.28);
  }
  .dshg-dist-x {
    display: flex;
    justify-content: space-between;
    padding-left: 44px;
    font-size: 10px;
    color: var(--dshg-text-3);
    font-variant-numeric: tabular-nums;
  }
  .dshg-dist-hint {
    font-size: 11px;
    color: var(--dshg-text-3);
    margin-top: 2px;
  }
  .dshg-dist-drawer {
    margin-top: 6px;
    padding: 10px 11px;
    border-radius: 10px;
    border: 1px solid var(--dshg-accent-border);
    background: var(--dshg-fill-subtle);
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .dshg-dist-drawer-hd {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 6px;
  }
  .dshg-dist-drawer-title {
    display: flex;
    align-items: center;
    gap: 6px;
    font-size: 12.5px;
    font-weight: 600;
    color: var(--dshg-text);
  }
  .dshg-dist-drawer-nav {
    display: flex;
    align-items: center;
    gap: 4px;
  }
  .dshg-mini-btn {
    appearance: none;
    border: 1px solid var(--dshg-border);
    background: var(--dshg-card);
    color: var(--dshg-text-2);
    border-radius: 6px;
    padding: 3px 8px;
    font-size: 11px;
    cursor: pointer;
    font-family: inherit;
    transition: background 0.12s ease, border-color 0.12s ease;
  }
  .dshg-mini-btn:hover:not(:disabled) {
    background: var(--dshg-card-hover);
    color: var(--dshg-text);
    border-color: var(--dshg-accent-border);
  }
  .dshg-mini-btn:disabled {
    opacity: 0.4;
    cursor: default;
  }
  .dshg-dist-mini-grid {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 6px;
  }
  .dshg-wrap[data-variant="main"] .dshg-dist-mini-grid {
    grid-template-columns: repeat(4, minmax(0, 1fr));
  }
  .dshg-dist-mini-cell {
    background: var(--dshg-card);
    border: 1px solid var(--dshg-border);
    border-radius: 8px;
    padding: 6px 8px;
    display: flex;
    flex-direction: column;
    gap: 2px;
    min-width: 0;
  }
  .dshg-stack-track {
    display: flex;
    width: 100%;
    height: 9px;
    border-radius: 99px;
    overflow: hidden;
    background: var(--dshg-fill);
    gap: 1px;
  }
  .dshg-stack-seg {
    height: 100%;
    transition: width 0.18s ease;
  }
  .dshg-stack-legend {
    display: flex;
    flex-wrap: wrap;
    gap: 5px 12px;
    font-size: 10.5px;
    color: var(--dshg-text-2);
    font-variant-numeric: tabular-nums;
  }
  .dshg-stack-item {
    display: inline-flex;
    align-items: center;
    gap: 5px;
  }
  .dshg-stack-dot {
    width: 7px;
    height: 7px;
    border-radius: 2px;
    flex-shrink: 0;
  }
  .dshg-drill-toggle {
    appearance: none;
    align-self: flex-start;
    border: 1px solid var(--dshg-border);
    background: var(--dshg-card);
    color: var(--dshg-text-2);
    border-radius: 99px;
    padding: 4px 10px;
    font-size: 11px;
    font-weight: 500;
    cursor: pointer;
    font-family: inherit;
    transition: border-color 0.12s ease, color 0.12s ease;
  }
  .dshg-drill-toggle:hover {
    border-color: var(--dshg-accent-border);
    color: var(--dshg-text);
  }
  .dshg-drill-box {
    border-top: 1px dashed var(--dshg-border);
    padding-top: 8px;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .dshg-drill-cols {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    gap: 8px;
  }
  .dshg-wrap[data-variant="main"] .dshg-drill-cols {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .dshg-drill-pane {
    background: var(--dshg-card);
    border: 1px solid var(--dshg-border);
    border-radius: 8px;
    padding: 8px 9px;
    display: flex;
    flex-direction: column;
    gap: 4px;
    min-width: 0;
  }
  .dshg-drill-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    font-size: 11px;
    font-variant-numeric: tabular-nums;
    padding: 2px 0;
  }
  .dshg-scope-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 6px;
    padding-top: 6px;
    border-top: 1px solid var(--dshg-border);
    margin-top: 2px;
  }
  .dshg-scope-btn {
    appearance: none;
    border: none;
    background: transparent;
    color: var(--dshg-text-3);
    font-size: 11px;
    cursor: pointer;
    padding: 2px 6px;
    border-radius: 4px;
    font-family: inherit;
  }
  .dshg-scope-btn:hover {
    color: var(--dshg-text);
    background: var(--dshg-fill);
  }
  .dshg-scope-panel {
    font-size: 11px;
    color: var(--dshg-text-3);
    background: var(--dshg-fill-subtle);
    border: 1px solid var(--dshg-border);
    border-radius: 7px;
    padding: 6px 9px;
  }
  .dshg-chart-area {
    display: flex;
    align-items: flex-end;
    gap: 8px;
    height: 146px;
    padding: 8px 4px 2px;
  }
  .dshg-chart-yaxis {
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    height: 122px;
    font-size: 10px;
    color: var(--dshg-text-3);
    text-align: right;
    min-width: 36px;
    font-variant-numeric: tabular-nums;
  }
  .dshg-chart-bars {
    flex: 1 1 auto;
    display: flex;
    align-items: flex-end;
    gap: 3px;
    height: 122px;
    border-bottom: 1px solid var(--dshg-border);
    padding-bottom: 2px;
    overflow: hidden;
  }
  .dshg-chart-col {
    flex: 1 1 0;
    min-width: 6px;
    height: 100%;
    display: flex;
    flex-direction: column;
    justify-content: flex-end;
    align-items: center;
    cursor: pointer;
  }
  .dshg-chart-bar {
    width: 100%;
    max-width: 24px;
    border-radius: 4px 4px 1px 1px;
    background: linear-gradient(180deg, #38bdf8 0%, #0284c7 100%);
    transition: opacity 0.12s ease, transform 0.12s ease;
    min-height: 2px;
  }
  .dshg-chart-col:hover .dshg-chart-bar {
    opacity: 0.88;
    transform: translateY(-1px);
  }
  .dshg-chart-x {
    display: flex;
    justify-content: space-between;
    padding-left: 44px;
    font-size: 10px;
    color: var(--dshg-text-3);
    font-variant-numeric: tabular-nums;
  }
  .dshg-table-wrap {
    overflow-x: auto;
    width: 100%;
  }
  .dshg-table {
    width: 100%;
    border-collapse: collapse;
    font-size: 11px;
    font-variant-numeric: tabular-nums;
  }
  .dshg-table th {
    text-align: left;
    padding: 6px 8px;
    font-weight: 500;
    color: var(--dshg-text-3);
    border-bottom: 1px solid var(--dshg-border);
    white-space: nowrap;
  }
  .dshg-table td {
    padding: 7px 8px;
    border-bottom: 1px solid rgba(127, 127, 127, 0.1);
    white-space: nowrap;
    color: var(--dshg-text);
  }
  .dshg-table tr:hover td {
    background: var(--dshg-fill-subtle);
  }
  .dshg-table tr.dshg-row-clickable {
    cursor: pointer;
  }
  .dshg-table tr.dshg-row-active td {
    background: var(--dshg-accent-soft);
  }
  .dshg-req-detail {
    border: 1px solid var(--dshg-accent-border);
    background: var(--dshg-fill-subtle);
    border-radius: 9px;
    padding: 9px 11px;
    display: flex;
    flex-direction: column;
    gap: 6px;
    font-size: 11px;
  }
  .dshg-calc-grid {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 7px;
  }
  .dshg-field {
    display: flex;
    flex-direction: column;
    gap: 3px;
    min-width: 0;
  }
  .dshg-field-lbl {
    font-size: 10px;
    color: var(--dsw-alias-label-tertiary);
    line-height: 1.2;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .dshg-status-ok {
    color: #10b981;
    font-weight: 600;
  }
  .dshg-status-err {
    color: #f59e0b;
    font-weight: 600;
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
    background: linear-gradient(90deg, #38bdf8, #6366f1);
  }
  .dshg-seg-2 {
    display: inline-flex;
    flex-wrap: wrap;
    gap: 3px;
    padding: 2px;
    border-radius: 8px;
    background: var(--dshg-fill-subtle);
    border: 1px solid var(--dshg-border);
    max-width: 100%;
  }
  .dshg-seg-2 .dshg-seg-btn {
    padding: 4px 9px;
  }
  .dshg-select {
    height: 29px;
    max-width: 100%;
    min-width: 0;
    border-radius: 8px;
    border: 1px solid var(--dshg-border);
    background: var(--dshg-fill-subtle);
    color: var(--dshg-text);
    font-family: inherit;
    font-size: 11.5px;
    padding: 0 8px;
    outline: none;
    cursor: pointer;
  }
  .dshg-wrap[data-variant="dock"] .dshg-calc-grid {
    grid-template-columns: minmax(0, 1fr);
  }
  .dshg-wrap[data-variant="dock"] .dshg-seg .dshg-seg-btn {
    font-size: 10.5px;
    padding: 5px 1px;
  }
  @media (max-width: 640px) {
    .dshg-wrap[data-variant="main"] .dshg-usage-grid6 {
      grid-template-columns: repeat(2, minmax(0, 1fr));
    }
    .dshg-wrap[data-variant="main"] .dshg-usage-grid4 {
      grid-template-columns: repeat(2, minmax(0, 1fr));
    }
    .dshg-wrap[data-variant="main"] .dshg-dist-mini-grid {
      grid-template-columns: repeat(2, minmax(0, 1fr));
    }
    .dshg-wrap[data-variant="main"] .dshg-drill-cols {
      grid-template-columns: minmax(0, 1fr);
    }
    .dshg-calc-grid {
      grid-template-columns: minmax(0, 1fr);
    }
    .dshg-seg .dshg-seg-btn {
      font-size: 10.5px;
      padding: 5px 1px;
    }
  }
`
