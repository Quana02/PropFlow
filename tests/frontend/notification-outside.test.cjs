const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const file = path.join(__dirname, '../../src/PropFlow.Web.Client/Features/Communication/Components/NotificationBell.razor.js');
const modulePromise = import('data:text/javascript;base64,' + fs.readFileSync(file).toString('base64'));

test('outside clicks dismiss an open bell, leaving inside and closed bells alone', async () => {
  const { listen } = await modulePromise;
  const calls = [];
  let onClick;
  let open = true;
  const bell = {
    isConnected: true,
    querySelector: selector => selector === '.notification-panel' && open,
    ownerDocument: {
      addEventListener(type, handler, capture) {
        assert.equal(type, 'click');
        assert.equal(capture, true);
        onClick = handler;
      },
      removeEventListener(type, handler, capture) {
        assert.equal(type, 'click');
        assert.equal(capture, true);
        assert.equal(handler, onClick);
        onClick = null;
      }
    }
  };
  const listener = listen(bell, { invokeMethodAsync: async method => calls.push(method) });
  const click = (...path) => onClick({ composedPath: () => path });

  click({}, bell);
  assert.deepEqual(calls, []);
  click({});
  assert.deepEqual(calls, ['DismissFromOutsideAsync']);
  open = false;
  click({});
  open = true;
  bell.isConnected = false;
  click({});
  assert.equal(calls.length, 1);
  listener.dispose();
  assert.equal(onClick, null);
});
