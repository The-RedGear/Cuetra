document.addEventListener('onEventReceived', function (obj) {
  const data = obj.detail;
  if (data.type === 'follow') $('#note').text(data.name + ' followed');
  if (data.type === 'donation') $('#note').text(data.name + ' donated ' + data.formattedAmount);
  if (data.type === 'subscription') $('#note').text(data.name + ' subscribed for ' + data.months);
});
