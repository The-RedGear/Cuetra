const chat = document.getElementById('chat');
const alertBox = document.getElementById('alert');
const client = new StreamerbotClient({
  host: '127.0.0.1',
  port: 8080,
  onConnect: (info) => { document.body.dataset.connected = info.name; },
});

function say(text) {
  alertBox.textContent = text;
}

client.on('Twitch.ChatMessage', ({ data }) => {
  const li = document.createElement('li');
  li.id = data.message.msgId;
  li.dataset.user = data.message.userId;
  const name = document.createElement('b');
  name.style.color = data.message.color;
  name.textContent = data.message.displayName + ': ';
  li.append(name);
  let text = data.message.message;
  const holder = document.createElement('span');
  holder.textContent = text;
  let html = holder.innerHTML;
  for (const emote of data.message.emotes) html = html.replace(emote.name, `<img src="${emote.imageUrl}">`);
  holder.innerHTML = html;
  li.append(holder);
  chat.append(li);
});
client.on('Twitch.ChatMessageDeleted', ({ data }) => document.getElementById(data.targetMessageId)?.remove());
client.on('Twitch.UserTimedOut', ({ data }) => document.querySelectorAll(`[data-user="${data.targetUser.id}"]`).forEach(e => e.remove()));
client.on('Twitch.Follow', ({ data }) => say(`${data.user.name} followed`));
client.on('Twitch.Sub', ({ data }) => say(`${data.user.name} subscribed at tier ${data.subTier / 1000}`));
client.on('Twitch.ReSub', ({ data }) => say(`${data.user.name} resubscribed for ${data.cumulativeMonths} months`));
client.on('Twitch.GiftSub', ({ data }) => say(`${data.user.name} gifted a sub to ${data.recipient.name}`));
client.on('Twitch.GiftBomb', ({ data }) => say(`${data.user.name} gifted ${data.total} subs`));
client.on('Twitch.Cheer', ({ data }) => say(`${data.user.name} cheered ${data.bits}`));
client.on('Twitch.Raid', ({ data }) => say(`${data.raider.name} raided with ${data.viewers}`));
client.on('StreamElements.Tip', ({ data }) => say(`${data.username} tipped ${data.formattedAmount}`));
client.on('General.Custom', ({ data }) => say(`custom ${data.hello}`));
