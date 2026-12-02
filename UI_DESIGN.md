# UI design specification

## Design identity and sizing

A restrained Windows-native utility inspired by the compact notch interaction of MacroStudio, not a copy of its artwork. One continuous top-edge surface, not a collection of floating windows. Use Segoe UI; semibold headings, regular labels; adequate spacing and contrast. Reference dimensions from planning: closed notch 120 × 24 device-independent units; expanded panel about 360 wide, approximately 540 high with all example sections open; radius about 14. These are prototype targets, not fixed physical pixels. Earlier drawings used approximately 320 × 480; use the later 360 reference, subject to visual verification. Height follows content, maximum constrained by available screen; if necessary scroll content without squeezing controls. No user resize handles. Keep controls readable at 100–200% and mixed-monitor DPI. Use matte solid fills, no gradient, neon, decorative background or dimming overlay. Respect system/light/dark theme; do not treat mock palette as a final theme token set.

## States and geometry

```text
Closed (screen top edge)        Expanded (same continuous surface)
─────────┌──────────┐───────     ─────────┌────────────────────────────┐────
         └─ handle ─┘                    │ AI Token Bar    P U R S   │
                                         │ [logo] Codex           R v │
                                         │ 5-hour limit          78% │
                                         │ ━━━━━━━━━━━━━━────────── │
                                         │ Weekly limit          62% │
                                         │ ━━━━━━━━━━━───────────── │
                                         │ Last successful update ...│
                                         │ [logo] Claude Code     R > │
                                         │ [logo] Antigravity     R > │
                                         ╰────────────────────────────╯
P pin; U application update; R quota refresh; S settings.
```

Notch: blank except drag handle; no logo, label or percentage in closed state. Top edge flush; lower corners rounded. Initially centered on primary screen; horizontal free drag constrained to screen width; collapse during drag. Persist position on drag completion. Hover opens downwards after 50 ms, closes after 100 ms when pointer leaves the combined interactive surface. 100 ms opening/closing animation; disable animation with setting. Avoid stealing focus on passive hover; clickable controls remain keyboard accessible. Pin toggles session-only keep-open. Settings opening also holds panel open; outside click or gear closes settings, then normal hover/pin rules resume. Moving between panel and popover or its dropdown is not leaving the interactive surface. Pin remains independent of settings. Hidden notch shows no panel unless explicitly accessed/revealed.

### Layer rules

1. Main notch/panel surface: fixed logical width, content-driven height, no user resize.
2. Settings: compact anchored right-aligned popover overlay at gear. Never resize, reflow, dim or blur underlying quota panel. No separate centered settings window. Popover layout may adapt to available screen size, never be user-resizable; scroll internally when required. Maintain comfortable spacing.
3. Dropdown: separate top layer above both; one open at a time; does not resize settings or main panel. Close dropdown on selection or click outside it; outside click also closes settings if outside the whole settings surface.

Five reference states to visually verify: notch closed; expanded panel; settings open; settings + refresh dropdown; settings + theme dropdown. Additional approved states: pinned panel, disconnected provider, active refresh, stale data, connection consent, About, update available, confirmation, updating, failure/retry. Keep all existing controls and geometry stable when unrelated states change. Confirmations are compact UI, exact placement to be approved if visual ambiguity remains; do not transform settings into a modal.

Opening settings moves keyboard focus into the popover. Escape dismisses the current dropdown first. A second Escape closes settings and restores focus to the gear when the notch remains visible. In hover reset mode, the reset time is also available through keyboard focus and accessibility help text.

## Header and provider rows

Header order: title at left, right-aligned pin, application update icon, global quota refresh, settings gear. Update icon gray normally, blue (#3B82F6 reference) when a verified eligible newer release is detected; click available update opens "Update AI Token Bar?" with Cancel and Update. No update executes without consent. Update uses loading animation only, not progress percentage/bytes. Failure warning with Retry; retain previous working version. Global refresh is distinct from update check. Each provider row: provider logo and name at left, individual refresh icon immediately left of chevron at right. Expanded chevron down; collapsed right. Spinner replaces that provider's refresh icon only during actual operation, never replaces quota bars. Stable alignment for every section.

Provider ordering and mock rows (illustrations, never live defaults):

| Provider / group | 5-hour example | Weekly example | Reference bar |
|---|---:|---:|---|
| Codex | 78% | 62% | #22C55E |
| Claude Code | 85% | 45% | #FB923C |
| Antigravity / Gemini | 72% | 54% | #3B82F6 |
| Antigravity / Claude & GPT | 45% | 32% | #FB923C |

Actual available windows/group names must be confirmed per provider and release. These sample Antigravity groups are provisional, not proof of current plan entitlement. Do not add unsupported or newly introduced quota types automatically. All tracks same width and thickness; label left, percentage right on row above full track, same font size and weight. Default remaining; used selection changes both fill and label. Reserve layout for reset hover/always/hidden. Show last successful timestamp below provider's rows, not fabricated. Fade stale bar color, include explanatory text, no color-only state cues. If no sample use dash; if disconnected keep header and collapsed section with Not connected. Show connection action when applicable.

Use official permitted provider marks: OpenAI black in light and white in dark, Claude orange, Antigravity multicolor. Verify usage permissions and use SVG/vector or properly scaled assets. The Phase 2 preview reserves the provider mark slots pending asset verification.

## Settings layout

Recommended grouping is a design convention, not new feature approval. Keep one right-aligned popover and no resizing by user.

| Control | Default / behavior |
|---|---|
| Run on Windows startup | On (installer opt-out) |
| Low quota notification | Off by default; configurable toggle |
| Notification threshold | Default 10%; choices 5, 10, 15, 20, 25% |
| Remember expanded sections | Toggle, default remember |
| Interface animations | On; 100 ms |
| Automatic refresh | Default 5 min; choices 1/2/5/10/15 min |
| Theme | Windows / Dark / Light |
| Language | System / Turkish / English; English fallback |
| Quota display | Remaining / Used |
| Reset time | Hover / Always / Hidden |
| Display selection | Connected displays, default primary |
| Reset notch position | Restore center of selected display |
| Provider connections | Connect / Disconnect when supported, consented configuration |
| About / Check for updates | Actual version, developer, license, repo, issues, check |
| Exit | Stop application |

No fullscreen-hide control, stats, history, telemetry, tray toggle or manual width/height. Settings apply immediately, auto-save; no Save button. Tray menu is separate and only contains the approved right-click entries.

## Localization and accessibility

Examples of equivalent UI strings: Not connected / Bağlı değil; Last successful update / Son başarılı güncelleme; Waiting for new quota data / Yeni kota verisi bekleniyor; Quota unavailable. Displayed data is not current. / Kota bilgisi alınamadı. Gösterilen veriler güncel değil.; Cancel / Vazgeç; Update / Güncelle; Retry / Tekrar dene; Exit / Uygulamadan çık. Provide accessible names for icon-only controls, keyboard focus indicators, tooltips, readable stale states, sensible tab order and no text clipping in either language. Respect theme contrast and DPI. Final screenshots should show all states in both themes and languages; monochrome blueprint is a design review aid, not a third app theme.
