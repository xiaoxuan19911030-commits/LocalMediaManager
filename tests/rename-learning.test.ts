import assert from 'node:assert/strict'
import test from 'node:test'
import { suggestLearnRules } from '../src/utils/renameLearning.ts'

test('suggestLearnRules extracts removed brackets and skips already known noise words', () => {
  const rules = suggestLearnRules(
    [
      {
        rawSourceName: '【最新流出】小桃-公园勾引+五星.mp4',
        draftName: '【最新流出】小桃-公园勾引+五星.mp4',
        editedName: '小桃-公园勾引+五星.mp4',
      },
      {
        rawSourceName: '【已收录】测试片+五星.mp4',
        draftName: '【已收录】测试片+五星.mp4',
        editedName: '测试片+五星.mp4',
      },
    ],
    ['【已收录】'],
    [],
  )

  assert.deepEqual(rules, [{ kind: 'noise', from: '【最新流出】' }])
})

test('suggestLearnRules extracts studio/actor alias shortening and respects existing aliases', () => {
  const rules = suggestLearnRules(
    [
      {
        rawSourceName: '太子极品探花-短发返场+五星.mp4',
        draftName: '太子极品探花-短发返场+五星.mp4',
        editedName: '太子探花-短发返场+五星.mp4',
      },
      {
        rawSourceName: '老哥探花精选-双飞+四星.mp4',
        draftName: '老哥探花精选-双飞+四星.mp4',
        editedName: '老哥探花-双飞+四星.mp4',
      },
    ],
    [],
    [{ from: '老哥探花精选', to: '老哥探花' }],
  )

  assert.deepEqual(rules, [{ kind: 'alias', from: '太子极品探花', to: '太子探花' }])
})

test('suggestLearnRules extracts boundary-delimited removed prefix', () => {
  const rules = suggestLearnRules([
    {
      rawSourceName: '国产精华 长腿嫩妻+四星.mp4',
      draftName: '国产精华 长腿嫩妻+四星.mp4',
      editedName: '长腿嫩妻+四星.mp4',
    },
  ])

  assert.deepEqual(rules, [{ kind: 'noise', from: '国产精华' }])
})
