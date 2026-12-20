/* LandCore: apply the saved light / dark / system theme before the first paint (ADR-108). External file because the CSP forbids inline scripts. */
(function () {
  try {
    var raw = localStorage.getItem('landbase-theme');
    var s = raw ? JSON.parse(raw) : null;
    var st = (s && s.state) || {};
    var p = st.preference || (s && s.version === 0 ? st.mode : null) || st.mode || 'system';
    var dark = p === 'dark' || (p !== 'light' && window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches);
    if (dark) document.documentElement.classList.add('dark');
  } catch (e) { /* storage unavailable: React applies the theme on start */ }
})();
