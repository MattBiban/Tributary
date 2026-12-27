'use strict';
/* Runs before the page is drawn, so the desk never flashes in the wrong colours. Black is the normal look. */
try { if (localStorage.dark === '') document.documentElement.classList.add('light'); } catch { }
