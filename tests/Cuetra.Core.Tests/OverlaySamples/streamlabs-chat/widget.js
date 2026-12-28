// Please use event listeners to run functions.
document.addEventListener('onLoad', function (obj) {
  document.body.dataset.loaded = 'yes';
});
document.addEventListener('onEventReceived', function (obj) {
  document.body.dataset.last = obj.detail.command || obj.detail.type;
});
