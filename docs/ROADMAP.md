# Baremetal Roadmap

Baremetal is a modern Windows deployment platform. It focuses on safe, repeatable, visible Windows provisioning from a validated profile, through WinPE, into optional post-install configuration.

**Status:** Active development  
**Current milestone:** v0.4 complete  
**Target stable release:** v1.0

## Vision

Baremetal is not a Windows ISO downloader.

Baremetal is a deployment platform for installing and configuring Windows in a way that is reliable, testable, repeatable, and understandable. The long-term goal is a clean desktop experience backed by strong engine contracts, safe automation, and extensible architecture.

Long-term goals:

- Enterprise-quality architecture.
- Reproducible deployments.
- Strong validation before destructive work.
- Safe provisioning with visible steps.
- Offline-first workflows.
- Extensible providers and plugins.
- A clean, modern Studio UI.
- Complete beginner-friendly and developer documentation.

## Project Principles

1. Reliability always wins over feature count.
2. Every feature must be testable.
3. Destructive operations must support validation, preview/dry-run, and recovery where possible.
4. No hidden behavior.
5. Existing workflows must keep working.
6. Internet access must be optional unless the user explicitly requests an online feature.
7. Security, Secure Boot, TPM, licensing, and user consent must not be bypassed.
8. Architecture comes before implementation.

## Version Roadmap

| Version | Focus | Status |
|---------|-------|--------|
| v0.1 | Foundation engine | Complete |
| v0.2 | Baremetal Studio | Complete |
| v0.3 | Bootable USB Creator and deployment system hardening | Complete |
| v0.3.1 | Windows Media Acquisition | Closed / archived / deferred |
| v0.4 | Post-Provision application installation | Complete |
| v0.5 | Driver Management | Planned |
| v0.6 | System Customization | Planned |
| v0.7 | Imaging | Planned |
| v0.8 | Enterprise workflows | Planned |
| v0.9 | Plugin system | Planned |
| v1.0 | Stable release | Planned |

## v0.1 Foundation

Goal: create the first working deployment engine.

Completed scope:

- repository structure;
- PowerShell deployment engine;
- profile loading and validation;
- provision plan generation;
- disk selection and partition layout;
- image apply path;
- unattended setup generation;
- boot configuration;
- logging;
- QEMU smoke path.

Success criteria: Baremetal can deploy through the supported demo/smoke path reliably.

Status: complete.

## v0.2 Studio

Goal: create a modern desktop UI over the engine.

Completed scope:

- WPF Baremetal Studio shell;
- deployment wizard;
- profile editing flow;
- validation pages;
- plan preview;
- WhatIf dry-run mode;
- JSONL engine bridge;
- diagnostics export and secret redaction.

Success criteria: users can configure and preview a deployment without using the command line.

Status: complete.

## v0.3 Deployment System And USB Creator

Goal: complete practical deployment media workflows and harden the provisioning path.

Completed scope:

- WinPE support;
- ESP creation;
- EFI configuration;
- disk partitioning;
- image application;
- unattended configuration;
- bootable USB Creator;
- local ISO to WIM/ESD resolution;
- ASUS/hardware-oriented validation work;
- COM1 and QEMU smoke improvements;
- deployment logging.

Success criteria: Baremetal can prepare bootable media and install Windows on supported real hardware with user-supplied Windows media.

Status: complete.

## v0.3.1 Windows Media Acquisition

Purpose: add an official-media acquisition subsystem while preserving the existing local media workflow.

Completed and retained architecture:

- media provider interfaces;
- Microsoft catalog parser;
- product/release/architecture/language selection;
- HTTPS and allowlisted-host validation;
- resumable download metadata;
- integrity comparison where metadata is available;
- metadata cache;
- browser fallback boundary.

Current status:

- Closed and archived.
- Studio UI is hidden.
- Code and tests are retained.
- The subsystem is deferred for a future version.

Important boundary: Baremetal does not claim a Microsoft-supported download API and does not scrape Microsoft HTML pages.

## v0.4 Post-Provision

Goal: configure Windows automatically after installation.

Completed Studio scope:

- application catalog;
- search;
- categories;
- multi-select;
- persisted selections.

Completed deployment scope:

- isolated PostProvision runner;
- durable state;
- retries;
- single-instance lock;
- machine-scope install preference;
- user-scope fallback;
- first administrator sign-in execution;
- scheduled task registration;
- automatic cleanup;
- terminal summary generation.

Current providers:

- Winget;
- mock provider for safe smoke validation.

Future provider ideas:

- Chocolatey;
- Scoop;
- offline installers.

Status: complete.

## v0.5 Driver Management

Goal: install hardware drivers safely.

Planned scope:

- automatic hardware detection;
- driver matching;
- manufacturer packages;
- offline driver repository;
- export installed drivers;
- import drivers;
- signature verification;
- rollback support;
- duplicate prevention;
- unsupported hardware detection.

## v0.6 System Customization

Goal: customize Windows before or around first boot in documented, reversible ways.

Planned scope:

- Windows Features;
- Optional Components;
- Language Packs;
- Capabilities;
- Start Menu settings;
- Taskbar settings;
- Explorer settings;
- registry templates;
- services;
- scheduled tasks;
- local policies.

## v0.7 Imaging

Goal: capture and restore known-good deployments.

Planned scope:

- capture current installation;
- create custom WIM;
- compression;
- verification;
- image restore;
- incremental image metadata;
- restore validation.

## v0.8 Enterprise

Goal: add repeatable workflows for larger environments.

Planned scope:

- deployment templates;
- reusable profiles;
- project export/import;
- encrypted secrets;
- audit reports;
- deployment history;
- multi-machine workflows.

## v0.9 Plugins

Goal: provide a public extension API.

Planned scope:

- SDK;
- plugin loader;
- plugin permissions;
- version compatibility;
- sandbox execution;
- Studio extensions.

## v1.0 Stable Release

Goal: make Baremetal production-ready.

Required scope:

- stable public APIs;
- complete user documentation;
- complete developer documentation;
- full testing;
- CI/CD;
- signed releases;
- official installer;
- automatic updates;
- recovery tools;
- Plugin SDK;
- enterprise documentation.

Quality requirements:

- no known critical bugs;
- all tests passing;
- complete safety documentation;
- complete migration notes where required;
- clear support boundaries.

## Definition Of Done

A feature is complete only when:

- architecture is approved or follows an existing approved pattern;
- implementation is finished;
- documentation is updated;
- tests are added;
- regression tests pass;
- repository audit passes;
- manual validation is completed or explicitly documented as deferred;
- release notes are updated when needed;
- no critical known issues remain.
