import fs from 'node:fs'
import path from 'node:path'
import { atomicWriteText, resolveDshHome } from './governance.mjs'

export const USAGE_PRICING_REL = path.join('guard-state', 'usage-pricing.json')
export const USAGE_PRICING_SCHEMA = 1
export const WEEKEND_OFFPEAK_EFFECTIVE_MS = Date.parse('2026-08-22T16:00:00Z')

export const DEFAULT_PEAK_HOLIDAYS = [
  '2026-09-25',
  '2026-09-26',
  '2026-09-27',
  '2026-10-01',
  '2026-10-02',
  '2026-10-03',
  '2026-10-04',
  '2026-10-05',
  '2026-10-06',
  '2026-10-07',
]

export const DEFAULT_PRICING_CONFIG = Object.freeze({
  schemaVersion: USAGE_PRICING_SCHEMA,
  currency: 'USD',
  usdToCnyRate: 7.2,
  useOfficialCny: true,
  peakPricingEnabled: true,
  providerMultipliers: {},
  modelOverrides: {},
  holidays: DEFAULT_PEAK_HOLIDAYS,
})

const UNSAFE_KEYS = new Set(['__proto__', 'constructor', 'prototype'])

const LOCAL_PROVIDER_IDS = new Set([
  'local',
  'lmstudio',
  'ollama',
  'jan',
  'gpt4all',
  'koboldcpp',
  'llamacpp',
  'llama-cpp',
  'localai',
  'vllm',
  'sglang',
  'tabbyapi',
  'lmdeploy',
  'oobabooga',
  'text-generation-webui',
  'llama-server',
])

const LOCAL_MODEL_PREFIXES = [
  'lmstudio:',
  'lmstudio/',
  'ollama:',
  'ollama/',
  'jan:',
  'jan/',
  'gpt4all:',
  'gpt4all/',
  'koboldcpp:',
  'koboldcpp/',
  'llamacpp:',
  'llamacpp/',
  'llama-cpp:',
  'llama-cpp/',
  'localai:',
  'localai/',
  'vllm:',
  'vllm/',
  'sglang:',
  'sglang/',
  'tabbyapi:',
  'tabbyapi/',
  'lmdeploy:',
  'lmdeploy/',
  'gguf:',
  'local:',
]

// Published rates per 1M tokens (USD baseline + optional official mainland CNY + optional peak/longContext).
const RAW_CATALOG = [
  // DeepSeek official (peak 2x during BJT weekday 09:00-12:00 / 14:00-18:00; weekends & holidays off-peak)
  {
    id: 'deepseek-v4.1-flash',
    provider: 'deepseek',
    family: 'DeepSeek V4.1',
    billingMode: 'deepseek-peak',
    input: 0.15,
    output: 0.6,
    cacheRead: 0.003,
    cacheWrite: 0.003,
    cny: { input: 1.0, output: 4.0, cacheRead: 0.02, cacheWrite: 0.02 },
  },
  {
    id: 'deepseek-flash',
    provider: 'deepseek',
    family: 'DeepSeek V4.1',
    billingMode: 'deepseek-peak',
    input: 0.15,
    output: 0.6,
    cacheRead: 0.003,
    cacheWrite: 0.003,
    cny: { input: 1.0, output: 4.0, cacheRead: 0.02, cacheWrite: 0.02 },
  },
  {
    id: 'deepseek-v4-flash',
    provider: 'deepseek',
    family: 'DeepSeek V4',
    billingMode: 'deepseek-peak',
    input: 0.15,
    output: 0.6,
    cacheRead: 0.003,
    cacheWrite: 0.003,
    cny: { input: 1.0, output: 4.0, cacheRead: 0.02, cacheWrite: 0.02 },
  },
  {
    id: 'deepseek-v4-flash-vision-exp',
    provider: 'deepseek',
    family: 'DeepSeek V4',
    billingMode: 'deepseek-peak',
    input: 0.15,
    output: 0.6,
    cacheRead: 0.003,
    cacheWrite: 0.003,
    cny: { input: 1.0, output: 4.0, cacheRead: 0.02, cacheWrite: 0.02 },
  },
  {
    id: 'deepseek-v4-pro',
    provider: 'deepseek',
    family: 'DeepSeek V4',
    billingMode: 'deepseek-peak',
    input: 0.66,
    output: 1.98,
    cacheRead: 0.022,
    cacheWrite: 0.022,
    cny: { input: 4.5, output: 13.5, cacheRead: 0.15, cacheWrite: 0.15 },
  },
  {
    id: 'deepseek-chat',
    provider: 'deepseek',
    family: 'DeepSeek Legacy',
    billingMode: 'flat',
    input: 0.27,
    output: 1.1,
    cacheRead: 0.07,
    cacheWrite: 0.07,
  },
  {
    id: 'deepseek-v3',
    provider: 'deepseek',
    family: 'DeepSeek Legacy',
    billingMode: 'flat',
    input: 0.27,
    output: 1.1,
    cacheRead: 0.07,
    cacheWrite: 0.07,
  },
  {
    id: 'deepseek-reasoner',
    provider: 'deepseek',
    family: 'DeepSeek Legacy',
    billingMode: 'flat',
    input: 0.55,
    output: 2.19,
    cacheRead: 0.14,
    cacheWrite: 0.14,
  },
  {
    id: 'deepseek-r1',
    provider: 'deepseek',
    family: 'DeepSeek Legacy',
    billingMode: 'flat',
    input: 0.55,
    output: 2.19,
    cacheRead: 0.14,
    cacheWrite: 0.14,
  },

  // OpenAI
  {
    id: 'gpt-6-astra',
    provider: 'openai',
    family: 'GPT-6',
    billingMode: 'flat',
    input: 10,
    output: 50,
    cacheRead: 1,
    cacheWrite: 12.5,
    longContext: { aboveInputTokens: 272000, input: 20, output: 75, cacheRead: 2, cacheWrite: 25 },
  },
  {
    id: 'gpt-5.6-sol',
    provider: 'openai',
    family: 'GPT-5.6',
    billingMode: 'flat',
    input: 5,
    output: 30,
    cacheRead: 0.5,
    cacheWrite: 6.25,
    longContext: { aboveInputTokens: 272000, input: 10, output: 45, cacheRead: 1, cacheWrite: 12.5 },
  },
  { id: 'gpt-5.6-terra', provider: 'openai', family: 'GPT-5.6', billingMode: 'flat', input: 2, output: 12, cacheRead: 0.2, cacheWrite: 2.5 },
  { id: 'gpt-5.6-luna', provider: 'openai', family: 'GPT-5.6', billingMode: 'flat', input: 0.2, output: 1.2, cacheRead: 0.02, cacheWrite: 0.25 },
  { id: 'gpt-5.5', provider: 'openai', family: 'GPT-5.5', billingMode: 'flat', input: 5, output: 30, cacheRead: 0.5, cacheWrite: 6.25 },
  { id: 'gpt-5.5-pro', provider: 'openai', family: 'GPT-5.5', billingMode: 'flat', input: 30, output: 180, cacheRead: 3, cacheWrite: 30 },
  { id: 'gpt-5.4', provider: 'openai', family: 'GPT-5.4', billingMode: 'flat', input: 2.5, output: 15, cacheRead: 0.25, cacheWrite: 3.125 },
  { id: 'gpt-5.4-mini', provider: 'openai', family: 'GPT-5.4', billingMode: 'flat', input: 0.75, output: 4.5, cacheRead: 0.075, cacheWrite: 0.94 },
  { id: 'gpt-5.4-nano', provider: 'openai', family: 'GPT-5.4', billingMode: 'flat', input: 0.2, output: 1.25, cacheRead: 0.02, cacheWrite: 0.25 },
  { id: 'gpt-5.3-codex', provider: 'openai', family: 'GPT-5.3', billingMode: 'flat', input: 1.75, output: 14, cacheRead: 0.175, cacheWrite: 2.19 },
  { id: 'gpt-5.2', provider: 'openai', family: 'GPT-5.2', billingMode: 'flat', input: 1.75, output: 14, cacheRead: 0.175, cacheWrite: 2.19 },
  { id: 'gpt-5.1', provider: 'openai', family: 'GPT-5.1', billingMode: 'flat', input: 1.07, output: 8.5, cacheRead: 0.107, cacheWrite: 1.34 },
  { id: 'gpt-5', provider: 'openai', family: 'GPT-5', billingMode: 'flat', input: 1.07, output: 8.5, cacheRead: 0.107, cacheWrite: 1.34 },
  { id: 'gpt-5-nano', provider: 'openai', family: 'GPT-5', billingMode: 'flat', input: 0.05, output: 0.4, cacheRead: 0.005, cacheWrite: 0.06 },
  { id: 'gpt-4.1', provider: 'openai', family: 'GPT-4.1', billingMode: 'flat', input: 2, output: 8, cacheRead: 0.5, cacheWrite: 2.5 },
  { id: 'gpt-4.1-mini', provider: 'openai', family: 'GPT-4.1', billingMode: 'flat', input: 0.4, output: 1.6, cacheRead: 0.1, cacheWrite: 0.5 },
  { id: 'gpt-4o', provider: 'openai', family: 'GPT-4o', billingMode: 'flat', input: 2.5, output: 10, cacheRead: 1.25, cacheWrite: 3.125 },
  { id: 'o3', provider: 'openai', family: 'o-series', billingMode: 'flat', input: 2, output: 8, cacheRead: 0.5, cacheWrite: 2.5 },
  { id: 'o4-mini', provider: 'openai', family: 'o-series', billingMode: 'flat', input: 1.1, output: 4.4, cacheRead: 0.275, cacheWrite: 1.375 },

  // Anthropic
  { id: 'claude-fable-5', provider: 'anthropic', family: 'Claude 5', billingMode: 'flat', input: 10, output: 50, cacheRead: 1, cacheWrite: 12.5 },
  { id: 'claude-opus-5', provider: 'anthropic', family: 'Claude 5', billingMode: 'flat', input: 5, output: 25, cacheRead: 0.5, cacheWrite: 6.25 },
  { id: 'claude-opus-4-8', provider: 'anthropic', family: 'Claude 4.8', billingMode: 'flat', input: 5, output: 25, cacheRead: 0.5, cacheWrite: 6.25 },
  { id: 'claude-opus-4-7', provider: 'anthropic', family: 'Claude 4.7', billingMode: 'flat', input: 5, output: 25, cacheRead: 0.5, cacheWrite: 6.25 },
  { id: 'claude-opus-4-6', provider: 'anthropic', family: 'Claude 4.6', billingMode: 'flat', input: 5, output: 25, cacheRead: 0.5, cacheWrite: 6.25 },
  { id: 'claude-opus-4-5', provider: 'anthropic', family: 'Claude 4.5', billingMode: 'flat', input: 5, output: 25, cacheRead: 0.5, cacheWrite: 6.25 },
  { id: 'claude-opus-4', provider: 'anthropic', family: 'Claude 4', billingMode: 'flat', input: 15, output: 75, cacheRead: 1.5, cacheWrite: 18.75 },
  { id: 'claude-sonnet-5', provider: 'anthropic', family: 'Claude 5', billingMode: 'flat', input: 3, output: 15, cacheRead: 0.3, cacheWrite: 3.75 },
  { id: 'claude-sonnet-4-6', provider: 'anthropic', family: 'Claude 4.6', billingMode: 'flat', input: 3, output: 15, cacheRead: 0.3, cacheWrite: 3.75 },
  { id: 'claude-sonnet-4-5', provider: 'anthropic', family: 'Claude 4.5', billingMode: 'flat', input: 3, output: 15, cacheRead: 0.3, cacheWrite: 3.75 },
  { id: 'claude-sonnet-4', provider: 'anthropic', family: 'Claude 4', billingMode: 'flat', input: 3, output: 15, cacheRead: 0.3, cacheWrite: 3.75 },
  { id: 'claude-haiku-4-5', provider: 'anthropic', family: 'Claude 4.5', billingMode: 'flat', input: 1, output: 5, cacheRead: 0.1, cacheWrite: 1.25 },

  // Google
  { id: 'gemini-4-argon', provider: 'google', family: 'Gemini 4', billingMode: 'flat', input: 4, output: 20, cacheRead: 0.2, cacheWrite: 4 },
  { id: 'gemini-4-hydrogen', provider: 'google', family: 'Gemini 4', billingMode: 'flat', input: 1.25, output: 10, cacheRead: 0.125, cacheWrite: 1.56 },
  { id: 'gemini-4-hydrogen-xhigh', provider: 'google', family: 'Gemini 4', billingMode: 'flat', input: 1.25, output: 10, cacheRead: 0.125, cacheWrite: 1.56 },
  { id: 'gemini-4-neon', provider: 'google', family: 'Gemini 4', billingMode: 'flat', input: 1.25, output: 10, cacheRead: 0.125, cacheWrite: 1.56 },
  { id: 'gemini-4-neon-xhigh', provider: 'google', family: 'Gemini 4', billingMode: 'flat', input: 1.25, output: 10, cacheRead: 0.125, cacheWrite: 1.56 },
  { id: 'gemini-3.8-flash', provider: 'google', family: 'Gemini 3.8', billingMode: 'flat', input: 0.75, output: 3.75, cacheRead: 0.075, cacheWrite: 0.042 },
  { id: 'gemini-3.7-flash', provider: 'google', family: 'Gemini 3.7', billingMode: 'flat', input: 0.75, output: 3.75, cacheRead: 0.075, cacheWrite: 0.075 },
  { id: 'gemini-3.6-flash', provider: 'google', family: 'Gemini 3.6', billingMode: 'flat', input: 1.5, output: 7.5, cacheRead: 0.15, cacheWrite: 0.15 },
  { id: 'gemini-3.5-flash', provider: 'google', family: 'Gemini 3.5', billingMode: 'flat', input: 1.5, output: 7.5, cacheRead: 0.15, cacheWrite: 0.15 },
  { id: 'gemini-3.1-pro', provider: 'google', family: 'Gemini 3.1', billingMode: 'flat', input: 2, output: 12, cacheRead: 0.2, cacheWrite: 2 },
  { id: 'gemini-3-flash', provider: 'google', family: 'Gemini 3', billingMode: 'flat', input: 0.5, output: 3, cacheRead: 0.05, cacheWrite: 0.5 },
  { id: 'gemini-2.5-pro', provider: 'google', family: 'Gemini 2.5', billingMode: 'flat', input: 1.25, output: 10, cacheRead: 0.125, cacheWrite: 1.56 },
  { id: 'gemini-2.5-flash', provider: 'google', family: 'Gemini 2.5', billingMode: 'flat', input: 0.3, output: 2.5, cacheRead: 0.03, cacheWrite: 0.38 },
  { id: 'gemini-2.5-flash-lite', provider: 'google', family: 'Gemini 2.5', billingMode: 'flat', input: 0.1, output: 0.4, cacheRead: 0.01, cacheWrite: 0.1 },

  // Qwen
  { id: 'qwen3.8-max', provider: 'alibaba', family: 'Qwen 3.8', billingMode: 'flat', input: 2, output: 6, cacheRead: 0.25, cacheWrite: 2.5 },
  { id: 'qwen3.8-flash', provider: 'alibaba', family: 'Qwen 3.8', billingMode: 'flat', input: 0.15, output: 0.47, cacheRead: 0.016, cacheWrite: 0.2 },
  { id: 'qwen3.7-max', provider: 'alibaba', family: 'Qwen 3.7', billingMode: 'flat', input: 2.5, output: 7.5, cacheRead: 0.5, cacheWrite: 3.125 },
  { id: 'qwen3.7-plus', provider: 'alibaba', family: 'Qwen 3.7', billingMode: 'flat', input: 0.4, output: 1.6, cacheRead: 0.04, cacheWrite: 0.5 },
  { id: 'qwen3.6-plus', provider: 'alibaba', family: 'Qwen 3.6', billingMode: 'flat', input: 0.5, output: 3, cacheRead: 0.05, cacheWrite: 0.625 },
  { id: 'qwen3.5-plus', provider: 'alibaba', family: 'Qwen 3.5', billingMode: 'flat', input: 0.2, output: 1.2, cacheRead: 0.02, cacheWrite: 0.25 },
  { id: 'qwen4-max', provider: 'qwen', family: 'Qwen 4', billingMode: 'flat', input: 1.2, output: 4.8, cacheRead: 0.12, cacheWrite: 1.2 },
  { id: 'qwen4-plus', provider: 'qwen', family: 'Qwen 4', billingMode: 'flat', input: 0.4, output: 1.6, cacheRead: 0.04, cacheWrite: 0.4 },

  // MiniMax
  {
    id: 'minimax-m4',
    provider: 'minimax',
    family: 'MiniMax M4',
    billingMode: 'flat',
    input: 0.8,
    output: 3.1,
    cacheRead: 0.05,
    cacheWrite: 0.05,
    cny: { input: 5, output: 20, cacheRead: 0.3, cacheWrite: 0.3 },
  },
  {
    id: 'minimax-m3',
    provider: 'minimax',
    family: 'MiniMax M3',
    billingMode: 'flat',
    input: 0.3,
    output: 1.2,
    cacheRead: 0.06,
    cacheWrite: 0.06,
    cny: { input: 2.1, output: 8.4, cacheRead: 0.42, cacheWrite: 0.42 },
    longContext: { aboveInputTokens: 512000, input: 0.6, output: 2.4, cacheRead: 0.12, cacheWrite: 0.12 },
  },
  { id: 'minimax-m2.7', provider: 'minimax', family: 'MiniMax M2', billingMode: 'flat', input: 0.3, output: 1.2, cacheRead: 0.06, cacheWrite: 0.06 },
  { id: 'minimax-m2.5', provider: 'minimax', family: 'MiniMax M2', billingMode: 'flat', input: 0.3, output: 1.2, cacheRead: 0.06, cacheWrite: 0.06 },

  // GLM (Z.ai)
  {
    id: 'glm-5.4',
    provider: 'z-ai',
    family: 'GLM-5',
    billingMode: 'flat',
    input: 1.4,
    output: 4.4,
    cacheRead: 0.26,
    cacheWrite: 0.26,
    cny: { input: 8, output: 28, cacheRead: 2, cacheWrite: 2 },
  },
  {
    id: 'glm-5.3',
    provider: 'z-ai',
    family: 'GLM-5',
    billingMode: 'flat',
    input: 1.4,
    output: 4.4,
    cacheRead: 0.26,
    cacheWrite: 0.26,
    cny: { input: 8, output: 28, cacheRead: 2, cacheWrite: 2 },
  },
  { id: 'glm-5.3-flash', provider: 'z-ai', family: 'GLM-5 Flash', billingMode: 'flat', input: 0.15, output: 0.5, cacheRead: 0.03, cacheWrite: 0.03 },
  { id: 'glm-5.2', provider: 'z-ai', family: 'GLM-5', billingMode: 'flat', input: 1.4, output: 4.4, cacheRead: 0.26, cacheWrite: 0.26 },
  { id: 'glm-5.1', provider: 'z-ai', family: 'GLM-5', billingMode: 'flat', input: 1.4, output: 4.4, cacheRead: 0.26, cacheWrite: 0.26 },

  // Kimi (Moonshot)
  {
    id: 'kimi-k3',
    provider: 'moonshot',
    family: 'Kimi K3',
    billingMode: 'flat',
    input: 3,
    output: 15,
    cacheRead: 0.3,
    cacheWrite: 0.3,
    cny: { input: 20, output: 100, cacheRead: 2, cacheWrite: 2 },
  },
  { id: 'kimi-k2.7-code', provider: 'moonshot', family: 'Kimi K2', billingMode: 'flat', input: 0.95, output: 4, cacheRead: 0.19, cacheWrite: 0.19 },
  { id: 'kimi-k2.6', provider: 'moonshot', family: 'Kimi K2', billingMode: 'flat', input: 0.95, output: 4, cacheRead: 0.16, cacheWrite: 0.16 },
  { id: 'kimi-k2.5', provider: 'moonshot', family: 'Kimi K2', billingMode: 'flat', input: 0.6, output: 3, cacheRead: 0.1, cacheWrite: 0.1 },

  // StepFun
  {
    id: 'step-5',
    provider: 'stepfun',
    family: 'Step-5',
    billingMode: 'flat',
    input: 1,
    output: 2.7,
    cacheRead: 0.1,
    cacheWrite: 0.1,
    cny: { input: 7, output: 20, cacheRead: 0.7, cacheWrite: 0.7 },
  },
  {
    id: 'step-3.7-flash',
    provider: 'stepfun',
    family: 'Step-3',
    billingMode: 'flat',
    input: 0.2,
    output: 1.15,
    cacheRead: 0.04,
    cacheWrite: 0.04,
    cny: { input: 1.35, output: 8.1, cacheRead: 0.27, cacheWrite: 0.27 },
  },
  {
    id: 'step-3.5-flash',
    provider: 'stepfun',
    family: 'Step-3',
    billingMode: 'flat',
    input: 0.1,
    output: 0.3,
    cacheRead: 0.02,
    cacheWrite: 0.02,
    cny: { input: 0.7, output: 2.1, cacheRead: 0.14, cacheWrite: 0.14 },
  },

  // xAI Grok
  { id: 'grok-4.6', provider: 'xai', family: 'Grok 4', billingMode: 'flat', input: 2, output: 6, cacheRead: 0.5, cacheWrite: 0.5 },
  { id: 'grok-4.5', provider: 'xai', family: 'Grok 4', billingMode: 'flat', input: 2, output: 6, cacheRead: 0.3, cacheWrite: 0.3 },
  { id: 'grok-4.3', provider: 'xai', family: 'Grok 4', billingMode: 'flat', input: 1.25, output: 2.5, cacheRead: 0.125, cacheWrite: 0.125 },

  // Xiaomi MiMo
  {
    id: 'mimo-v2.6-pro',
    provider: 'xiaomi',
    family: 'MiMo V2.6',
    billingMode: 'flat',
    input: 0.435,
    output: 0.87,
    cacheRead: 0.0036,
    cacheWrite: 0.0036,
    cny: { input: 3, output: 6, cacheRead: 0.025, cacheWrite: 0.025 },
  },
  {
    id: 'mimo-v2.6-flash',
    provider: 'xiaomi',
    family: 'MiMo V2.6',
    billingMode: 'flat',
    input: 0.14,
    output: 0.28,
    cacheRead: 0.0028,
    cacheWrite: 0.0028,
    cny: { input: 1, output: 2, cacheRead: 0.02, cacheWrite: 0.02 },
  },

  // Devin SWE
  { id: 'swe-2-1', provider: 'devin', family: 'SWE-2', billingMode: 'flat', input: 0.5, output: 2, cacheRead: 0.05, cacheWrite: 0.5 },
  { id: 'swe-2', provider: 'devin', family: 'SWE-2', billingMode: 'flat', input: 0.5, output: 2, cacheRead: 0.05, cacheWrite: 0.5 },
]

const REGEX_FALLBACK_PRICES = [
  { match: /gemini[-_ ]?4|hydrogen|neon/i, input: 1.25, output: 10.0, cacheRead: 0.125, cacheWrite: 1.56 },
  { match: /gemini[-_ ]?3|gemini[-_ ]?2\.5[-_ ]?pro/i, input: 1.25, output: 10.0, cacheRead: 0.31, cacheWrite: 1.56 },
  { match: /gemini[-_ ]?2\.5[-_ ]?flash/i, input: 0.3, output: 2.5, cacheRead: 0.075, cacheWrite: 0.38 },
  { match: /claude[-_ ]?(?:opus|fable)/i, input: 5.0, output: 25.0, cacheRead: 0.5, cacheWrite: 6.25 },
  { match: /claude[-_ ]?(?:sonnet|4|3\.7|3\.5)/i, input: 3.0, output: 15.0, cacheRead: 0.3, cacheWrite: 3.75 },
  { match: /claude[-_ ]?haiku/i, input: 1.0, output: 5.0, cacheRead: 0.1, cacheWrite: 1.25 },
  { match: /deepseek[-_ ]?v4\.1[-_ ]?flash|deepseek[-_ ]?flash/i, input: 0.15, output: 0.6, cacheRead: 0.003, cacheWrite: 0.003 },
  { match: /deepseek[-_ ]?v4[-_ ]?pro/i, input: 0.66, output: 1.98, cacheRead: 0.022, cacheWrite: 0.022 },
  { match: /deepseek[-_ ]?(?:reasoner|r1|chat|v3|v4)/i, input: 0.27, output: 1.1, cacheRead: 0.07, cacheWrite: 0.07 },
  { match: /minimax/i, input: 0.3, output: 1.2, cacheRead: 0.06, cacheWrite: 0.06 },
  { match: /gpt[-_ ]?6|gpt[-_ ]?5\.[56]/i, input: 5.0, output: 30.0, cacheRead: 0.5, cacheWrite: 6.25 },
  { match: /gpt[-_ ]?5|o3|o4/i, input: 1.75, output: 14.0, cacheRead: 0.175, cacheWrite: 2.19 },
  { match: /gpt[-_ ]?4o|gpt[-_ ]?4\.1/i, input: 2.5, output: 10.0, cacheRead: 1.25, cacheWrite: 3.12 },
  { match: /qwen|glm|kimi|step|swe-/i, input: 0.5, output: 2.0, cacheRead: 0.05, cacheWrite: 0.5 },
]

const DEFAULT_FALLBACK_RATE = { input: 1.0, output: 4.0, cacheRead: 0.1, cacheWrite: 1.25 }

function canonModelId(id) {
  return String(id || '')
    .normalize('NFKC')
    .toLowerCase()
    .replace(/^(?:models\/)+/i, '')
    .replace(/^[a-z0-9_-]+[/:]/, '')
    .replace(/[-_./:@](?:\d{4}-\d{2}-\d{2}|\d{8}|latest)$/i, '')
    .replace(/[\s._\-]+/g, '')
    .trim()
}

const EXACT_MAP = new Map()
const CANON_MAP = new Map()
for (const entry of RAW_CATALOG) {
  EXACT_MAP.set(entry.id.toLowerCase(), entry)
  const canon = canonModelId(entry.id)
  if (canon && !CANON_MAP.has(canon)) {
    CANON_MAP.set(canon, entry)
  }
}

function toFiniteNonNeg(val, fallback = 0) {
  const n = Number(val)
  return Number.isFinite(n) && n >= 0 ? n : fallback
}

function toFiniteRate(val, fallback = 0) {
  const n = Number(val)
  return Number.isFinite(n) && n >= 0 && n <= 100000 ? n : fallback
}

export function normalizeCurrency(raw) {
  return String(raw || '').trim().toUpperCase() === 'CNY' ? 'CNY' : 'USD'
}

export function normalizeProviderKey(rawProvider) {
  let s = String(rawProvider || '').trim().toLowerCase()
  if (s.startsWith('llm-')) s = s.slice(4)
  if (s.startsWith('modlens-')) s = s.slice(8)
  else if (s === 'deepseek-modlens') s = 'deepseek-official'
  return s || 'unknown'
}

export function isLocalOrigin(provider, modelId) {
  const p = normalizeProviderKey(provider)
  if (LOCAL_PROVIDER_IDS.has(p)) return true
  const m = String(modelId || '').trim().toLowerCase()
  return LOCAL_MODEL_PREFIXES.some((prefix) => m.startsWith(prefix))
}

export function sanitizePricingConfig(raw) {
  const src = raw && typeof raw === 'object' && !Array.isArray(raw) ? raw : {}
  const currency = normalizeCurrency(src.currency)
  const rawFx = Number(src.usdToCnyRate)
  const usdToCnyRate = Number.isFinite(rawFx) && rawFx >= 0.1 && rawFx <= 100 ? Number(rawFx.toFixed(4)) : 7.2
  const useOfficialCny = src.useOfficialCny !== false
  const peakPricingEnabled = src.peakPricingEnabled !== false

  const providerMultipliers = {}
  if (src.providerMultipliers && typeof src.providerMultipliers === 'object' && !Array.isArray(src.providerMultipliers)) {
    for (const [k, v] of Object.entries(src.providerMultipliers)) {
      const key = String(k || '').trim().toLowerCase().slice(0, 80)
      if (!key || UNSAFE_KEYS.has(key)) continue
      const num = Number(v)
      if (Number.isFinite(num) && num >= 0 && num <= 100) {
        providerMultipliers[key] = Number(num.toFixed(4))
      }
    }
  }

  const modelOverrides = {}
  if (src.modelOverrides && typeof src.modelOverrides === 'object' && !Array.isArray(src.modelOverrides)) {
    for (const [k, v] of Object.entries(src.modelOverrides)) {
      const key = String(k || '').trim().slice(0, 128)
      if (!key || UNSAFE_KEYS.has(key) || !v || typeof v !== 'object' || Array.isArray(v)) continue
      const freeLocal = v.freeLocal === true
      const multRaw = v.multiplier === undefined || v.multiplier === null || v.multiplier === '' ? undefined : Number(v.multiplier)
      const mult = multRaw !== undefined && Number.isFinite(multRaw) && multRaw >= 0 && multRaw <= 100 ? Number(multRaw.toFixed(4)) : undefined
      const row = {
        input: freeLocal ? 0 : toFiniteRate(v.input, 0),
        output: freeLocal ? 0 : toFiniteRate(v.output, 0),
        cacheRead: freeLocal ? 0 : toFiniteRate(v.cacheRead, 0),
        cacheWrite: freeLocal ? 0 : toFiniteRate(v.cacheWrite ?? v.cacheRead, 0),
        currency: normalizeCurrency(v.currency || 'USD'),
        freeLocal,
      }
      if (mult !== undefined) row.multiplier = mult
      modelOverrides[key] = row
    }
  }

  let holidays = DEFAULT_PEAK_HOLIDAYS
  if (Array.isArray(src.holidays)) {
    const clean = src.holidays
      .map((x) => String(x || '').trim())
      .filter((x) => /^\d{4}-\d{2}-\d{2}$/.test(x))
      .slice(0, 64)
    if (clean.length > 0 || src.holidays.length === 0) holidays = clean
  }

  return {
    schemaVersion: USAGE_PRICING_SCHEMA,
    currency,
    usdToCnyRate,
    useOfficialCny,
    peakPricingEnabled,
    providerMultipliers,
    modelOverrides,
    holidays,
  }
}

export function loadPricingConfig(dshHome) {
  const home = resolveDshHome(dshHome)
  const filePath = path.join(home, USAGE_PRICING_REL)
  try {
    const raw = fs.readFileSync(filePath, 'utf8')
    const parsed = JSON.parse(raw)
    return sanitizePricingConfig(parsed)
  } catch {
    return sanitizePricingConfig(DEFAULT_PRICING_CONFIG)
  }
}

export function savePricingConfig(dshHome, patch) {
  const home = resolveDshHome(dshHome)
  const current = loadPricingConfig(home)
  const nextRaw = {
    ...current,
    ...(patch && typeof patch === 'object' ? patch : {}),
    providerMultipliers:
      patch && patch.providerMultipliers !== undefined ? patch.providerMultipliers : current.providerMultipliers,
    modelOverrides: patch && patch.modelOverrides !== undefined ? patch.modelOverrides : current.modelOverrides,
  }
  const clean = sanitizePricingConfig(nextRaw)
  atomicWriteText(path.join(home, USAGE_PRICING_REL), JSON.stringify(clean, null, 2))
  return clean
}

export function isDeepSeekPeakAt(atMs, holidays = DEFAULT_PEAK_HOLIDAYS) {
  const ms = Number(atMs)
  if (!Number.isFinite(ms) || ms <= 0) return false
  if (ms >= WEEKEND_OFFPEAK_EFFECTIVE_MS) {
    const dayIndex = Math.floor((ms + 8 * 3600_000) / 86_400_000)
    const weekday = ((dayIndex + 4) % 7 + 7) % 7
    if (weekday === 0 || weekday === 6) return false
    const dateKey = new Date(dayIndex * 86_400_000).toISOString().slice(0, 10)
    if (Array.isArray(holidays) && holidays.includes(dateKey)) return false
  }
  const utcHour = new Date(ms).getUTCHours()
  return (utcHour >= 1 && utcHour < 4) || (utcHour >= 6 && utcHour < 10)
}

function findOverride(provider, model, overrides) {
  if (!overrides || typeof overrides !== 'object') return null
  const prov = normalizeProviderKey(provider)
  const mod = String(model || '').trim()
  const fullKey = `${prov}:${mod}`
  if (Object.hasOwn(overrides, fullKey)) return { key: fullKey, rule: overrides[fullKey] }
  if (mod && Object.hasOwn(overrides, mod)) return { key: mod, rule: overrides[mod] }
  const lowerMod = mod.toLowerCase()
  const lowerFull = `${prov}:${lowerMod}`
  for (const [k, v] of Object.entries(overrides)) {
    const lk = k.toLowerCase()
    if (lk === lowerFull || lk === lowerMod) return { key: k, rule: v }
  }
  return null
}

function lookupCatalogModel(model) {
  const raw = String(model || '').trim()
  if (!raw) return null
  const lower = raw.toLowerCase()
  if (EXACT_MAP.has(lower)) return EXACT_MAP.get(lower)
  const canon = canonModelId(raw)
  if (canon && CANON_MAP.has(canon)) return CANON_MAP.get(canon)
  return null
}

export function resolveModelRate(provider, model, rawConfig) {
  const config = sanitizePricingConfig(rawConfig)
  const normProv = normalizeProviderKey(provider)
  const modelName = String(model || '').trim()
  const provMult = Object.hasOwn(config.providerMultipliers, normProv) ? config.providerMultipliers[normProv] : 1

  const overrideHit = findOverride(normProv, modelName, config.modelOverrides)
  if (overrideHit && overrideHit.rule) {
    const r = overrideHit.rule
    const mult = r.multiplier !== undefined ? r.multiplier : provMult
    if (r.freeLocal) {
      return {
        source: 'override-local',
        billingMode: 'flat',
        isLocal: true,
        isEstimated: false,
        multiplier: mult,
        ratesUsd: { input: 0, output: 0, cacheRead: 0, cacheWrite: 0 },
        ratesCny: { input: 0, output: 0, cacheRead: 0, cacheWrite: 0 },
        hasOfficialCny: false,
      }
    }
    const baseRates = {
      input: toFiniteRate(r.input, 0),
      output: toFiniteRate(r.output, 0),
      cacheRead: toFiniteRate(r.cacheRead, 0),
      cacheWrite: toFiniteRate(r.cacheWrite ?? r.cacheRead, 0),
    }
    if (r.currency === 'CNY') {
      const fx = config.usdToCnyRate
      return {
        source: 'override',
        billingMode: 'flat',
        isLocal: false,
        isEstimated: false,
        multiplier: mult,
        ratesUsd: {
          input: baseRates.input / fx,
          output: baseRates.output / fx,
          cacheRead: baseRates.cacheRead / fx,
          cacheWrite: baseRates.cacheWrite / fx,
        },
        ratesCny: baseRates,
        hasOfficialCny: true,
      }
    }
    return {
      source: 'override',
      billingMode: 'flat',
      isLocal: false,
      isEstimated: false,
      multiplier: mult,
      ratesUsd: baseRates,
      ratesCny: null,
      hasOfficialCny: false,
    }
  }

  if (isLocalOrigin(normProv, modelName)) {
    return {
      source: 'local',
      billingMode: 'flat',
      isLocal: true,
      isEstimated: false,
      multiplier: provMult,
      ratesUsd: { input: 0, output: 0, cacheRead: 0, cacheWrite: 0 },
      ratesCny: { input: 0, output: 0, cacheRead: 0, cacheWrite: 0 },
      hasOfficialCny: false,
    }
  }

  const catalogHit = lookupCatalogModel(modelName)
  if (catalogHit) {
    return {
      source: 'catalog',
      billingMode: catalogHit.billingMode || 'flat',
      isLocal: false,
      isEstimated: false,
      multiplier: provMult,
      ratesUsd: {
        input: catalogHit.input,
        output: catalogHit.output,
        cacheRead: catalogHit.cacheRead,
        cacheWrite: catalogHit.cacheWrite ?? catalogHit.cacheRead,
      },
      ratesCny: catalogHit.cny || null,
      hasOfficialCny: Boolean(catalogHit.cny),
      longContext: catalogHit.longContext || null,
      matchedId: catalogHit.id,
    }
  }

  let fallback = DEFAULT_FALLBACK_RATE
  let billingMode = 'flat'
  for (const item of REGEX_FALLBACK_PRICES) {
    if (item.match.test(modelName)) {
      fallback = item
      if (/deepseek[-_ ]?(?:v4\.1[-_ ]?flash|flash|v4[-_ ]?pro)/i.test(modelName)) {
        billingMode = 'deepseek-peak'
      }
      break
    }
  }

  return {
    source: 'estimated',
    billingMode,
    isLocal: false,
    isEstimated: true,
    multiplier: provMult,
    ratesUsd: {
      input: fallback.input,
      output: fallback.output,
      cacheRead: fallback.cacheRead,
      cacheWrite: fallback.cacheWrite ?? fallback.cacheRead,
    },
    ratesCny: null,
    hasOfficialCny: false,
  }
}

export function calculateRequestCost(params = {}, rawConfig = DEFAULT_PRICING_CONFIG) {
  const config = sanitizePricingConfig(rawConfig)
  const input = toFiniteNonNeg(params.input, 0)
  const output = toFiniteNonNeg(params.output, 0)
  const cacheRead = toFiniteNonNeg(params.cacheRead, 0)
  const cacheWrite = toFiniteNonNeg(params.cacheWrite, 0)
  const atMs = Number(params.atMs) || 0
  const peakMode = params.peakMode === 'peak' || params.peakMode === 'offPeak' ? params.peakMode : 'auto'
  const fx = config.usdToCnyRate

  let resolved
  if (params.customRates && typeof params.customRates === 'object') {
    const cr = params.customRates
    const cur = normalizeCurrency(cr.currency || config.currency)
    const r = {
      input: toFiniteRate(cr.input, 0),
      output: toFiniteRate(cr.output, 0),
      cacheRead: toFiniteRate(cr.cacheRead, 0),
      cacheWrite: toFiniteRate(cr.cacheWrite ?? cr.cacheRead, 0),
    }
    resolved = {
      source: 'calculator-custom',
      billingMode: 'flat',
      isLocal: false,
      isEstimated: false,
      multiplier: 1,
      ratesUsd: cur === 'CNY' ? { input: r.input / fx, output: r.output / fx, cacheRead: r.cacheRead / fx, cacheWrite: r.cacheWrite / fx } : r,
      ratesCny: cur === 'CNY' ? r : null,
      hasOfficialCny: cur === 'CNY',
    }
  } else {
    resolved = resolveModelRate(params.provider, params.model, config)
  }

  const multiplier =
    params.multiplierOverride !== undefined &&
    params.multiplierOverride !== null &&
    Number.isFinite(Number(params.multiplierOverride)) &&
    Number(params.multiplierOverride) >= 0
      ? Number(params.multiplierOverride)
      : resolved.multiplier

  let tier = resolved.isLocal ? 'local' : resolved.source === 'override' ? 'custom' : resolved.isEstimated ? 'estimated' : 'flat'
  let usdRate = { ...resolved.ratesUsd }
  let cnyRate = resolved.ratesCny ? { ...resolved.ratesCny } : null
  let peakFactor = 1

  if (!resolved.isLocal && resolved.longContext && input + cacheRead + cacheWrite > resolved.longContext.aboveInputTokens) {
    tier = 'longContext'
    usdRate = {
      input: resolved.longContext.input,
      output: resolved.longContext.output,
      cacheRead: resolved.longContext.cacheRead,
      cacheWrite: resolved.longContext.cacheWrite ?? resolved.longContext.cacheRead,
    }
    cnyRate = null
  } else if (!resolved.isLocal && resolved.billingMode === 'deepseek-peak') {
    if (!config.peakPricingEnabled) {
      tier = 'offPeak'
    } else if (peakMode === 'peak') {
      peakFactor = 2
      tier = 'peak'
    } else if (peakMode === 'offPeak') {
      tier = 'offPeak'
    } else if (atMs > 0 && isDeepSeekPeakAt(atMs, config.holidays)) {
      peakFactor = 2
      tier = 'peak'
    } else {
      tier = 'offPeak'
    }
  }

  const effUsd = {
    input: usdRate.input * peakFactor * multiplier,
    output: usdRate.output * peakFactor * multiplier,
    cacheRead: usdRate.cacheRead * peakFactor * multiplier,
    cacheWrite: usdRate.cacheWrite * peakFactor * multiplier,
  }
  const useOfficialCnyRates = Boolean(cnyRate && (config.useOfficialCny || resolved.source === 'override' || resolved.source === 'calculator-custom'))
  const effCny = useOfficialCnyRates
    ? {
        input: cnyRate.input * peakFactor * multiplier,
        output: cnyRate.output * peakFactor * multiplier,
        cacheRead: cnyRate.cacheRead * peakFactor * multiplier,
        cacheWrite: cnyRate.cacheWrite * peakFactor * multiplier,
      }
    : {
        input: effUsd.input * fx,
        output: effUsd.output * fx,
        cacheRead: effUsd.cacheRead * fx,
        cacheWrite: effUsd.cacheWrite * fx,
      }

  const usdIn = (input * effUsd.input) / 1_000_000
  const usdOut = (output * effUsd.output) / 1_000_000
  const usdCr = (cacheRead * effUsd.cacheRead) / 1_000_000
  const usdCw = (cacheWrite * effUsd.cacheWrite) / 1_000_000
  const costUsd = usdIn + usdOut + usdCr + usdCw

  const cnyIn = (input * effCny.input) / 1_000_000
  const cnyOut = (output * effCny.output) / 1_000_000
  const cnyCr = (cacheRead * effCny.cacheRead) / 1_000_000
  const cnyCw = (cacheWrite * effCny.cacheWrite) / 1_000_000
  const costCny = cnyIn + cnyOut + cnyCr + cnyCw

  const currency = config.currency
  const currencySymbol = currency === 'CNY' ? '¥' : '$'
  const dispRates = currency === 'CNY' ? effCny : effUsd
  const inputCost = currency === 'CNY' ? cnyIn : usdIn
  const outputCost = currency === 'CNY' ? cnyOut : usdOut
  const cacheReadCost = currency === 'CNY' ? cnyCr : usdCr
  const cacheWriteCost = currency === 'CNY' ? cnyCw : usdCw
  const displayCost = currency === 'CNY' ? costCny : costUsd

  const uncachedEquivalentForCache = (cacheRead * dispRates.input) / 1_000_000
  const cacheSavedDisplay = Math.max(0, uncachedEquivalentForCache - cacheReadCost)

  const tierLabels = {
    local: '本地免费',
    custom: '自定义单价',
    peak: '峰时段 2×',
    offPeak: '谷时段',
    longContext: '长上下文阶梯',
    flat: '标准单价',
    estimated: '参考估算',
  }

  return {
    currency,
    currencySymbol,
    usdToCnyRate: fx,
    costUsd: Number.isFinite(costUsd) && costUsd > 0 ? costUsd : 0,
    costCny: Number.isFinite(costCny) && costCny > 0 ? costCny : 0,
    displayCost: Number.isFinite(displayCost) && displayCost > 0 ? displayCost : 0,
    inputCost: Number.isFinite(inputCost) ? inputCost : 0,
    outputCost: Number.isFinite(outputCost) ? outputCost : 0,
    cacheReadCost: Number.isFinite(cacheReadCost) ? cacheReadCost : 0,
    cacheWriteCost: Number.isFinite(cacheWriteCost) ? cacheWriteCost : 0,
    cacheSavedDisplay: Number.isFinite(cacheSavedDisplay) ? cacheSavedDisplay : 0,
    multiplier,
    peakFactor,
    tier,
    tierLabel: tierLabels[tier] || '标准单价',
    isLocal: resolved.isLocal,
    isEstimated: resolved.isEstimated,
    rates: {
      input: Number(dispRates.input.toFixed(6)),
      output: Number(dispRates.output.toFixed(6)),
      cacheRead: Number(dispRates.cacheRead.toFixed(6)),
      cacheWrite: Number(dispRates.cacheWrite.toFixed(6)),
      currency,
    },
  }
}

export function listBuiltInPricingCatalog() {
  const seen = new Set()
  const out = []
  for (const item of RAW_CATALOG) {
    if (seen.has(item.id)) continue
    seen.add(item.id)
    out.push({
      id: item.id,
      provider: item.provider,
      family: item.family,
      billingMode: item.billingMode || 'flat',
      input: item.input,
      output: item.output,
      cacheRead: item.cacheRead,
      cacheWrite: item.cacheWrite ?? item.cacheRead,
      cny: item.cny || null,
      longContext: item.longContext || null,
    })
  }
  return out
}
