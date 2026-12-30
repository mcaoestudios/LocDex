import test from 'node:test';
import assert from 'node:assert/strict';
import { runJobLoop } from '../scripts/LocDexJobLoop.mjs';

const options = {
  endpoint: 'http://127.0.0.1:8081/v1', model: 'fixture', maxTokens: 1000,
  maxToolCalls: 10, tools: [{function: {name: 'read_file'}}],
  messages: [{role: 'user', content: 'Read the file'}], executeTool: async () => 'contents',
};
const response = (message, finish_reason = 'stop') => ({ok: true,
  json: async () => ({choices: [{message, finish_reason}]}),
});

test('invalid budgets fail before inference', async () => {
  let called = false;
  await assert.rejects(runJobLoop({...options, maxToolCalls: 0, request: async () => { called = true; }}), /preflight/);
  assert.equal(called, false);
});

test('compaction retains all active user requests', async () => {
  const messages = [{role: 'system', content: 'Project rules'},
    {role: 'user', content: 'First requirement'}, {role: 'user', content: 'Second requirement'}];
  for (let i = 0; i < 12; i++) {
    messages.push({role: 'assistant', content: null, tool_calls: [{id: String(i)}]},
      {role: 'tool', tool_call_id: String(i), content: 'evidence '.repeat(500)});
  }
  let finalRequest, summaries = 0;
  const request = async (_url, init) => {
    const body = JSON.parse(init.body);
    if (body.messages[0].content.startsWith('Summarise historical')) {
      summaries++;
      return response({content: 'Earlier evidence summarized'});
    }
    finalRequest = body;
    return response({content: 'Done'});
  };
  const result = await runJobLoop({...options, messages, contextLimit: 40000, request});
  assert.equal(result.reply, 'Done');
  assert.ok(summaries > 0);
  assert.ok(finalRequest.messages.some(m => m.content === 'First requirement'));
  assert.ok(finalRequest.messages.some(m => m.content === 'Second requirement'));
  assert.ok(finalRequest.messages.some(m => m.content === 'Project rules'));
});

test('invalid tool batch executes nothing', async () => {
  let count = 0;
  const calls = ['read_file', 'unavailable'].map((name, i) => ({id: String(i), type: 'function',
    function: {name, arguments: '{}'}}));
  await assert.rejects(runJobLoop({...options, request: async () => response({tool_calls: calls}, 'tool_calls'),
    executeTool: async () => { count++; return ''; }}), /invalid or unavailable/);
  assert.equal(count, 0);
});
