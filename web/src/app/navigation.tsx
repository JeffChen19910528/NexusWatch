import {
  AlertOutlined, ApartmentOutlined, ApiOutlined, AuditOutlined, CloudServerOutlined, ClusterOutlined, DashboardOutlined,
  DesktopOutlined, FundOutlined, GlobalOutlined, HddOutlined, LineChartOutlined, SettingOutlined, ToolOutlined,
} from '@ant-design/icons';
import { lazy } from 'react';
import type { ReactNode } from 'react';
import { msg } from '../lib/i18n';

const Overview = lazy(() => import('../pages/Overview'));
const Servers = lazy(() => import('../pages/Servers'));
const Iis = lazy(() => import('../pages/Iis'));
const Vms = lazy(() => import('../pages/Vms'));
const Disks = lazy(() => import('../pages/Disks'));
const Network = lazy(() => import('../pages/Network'));
const Services = lazy(() => import('../pages/Services'));
const Alerts = lazy(() => import('../pages/Alerts'));
const Analytics = lazy(() => import('../pages/Analytics'));
const Topology = lazy(() => import('../pages/Topology'));
const Capacity = lazy(() => import('../pages/Capacity'));
const Agents = lazy(() => import('../pages/Agents'));
const Settings = lazy(() => import('../pages/Settings'));
const AuditLogs = lazy(() => import('../pages/AuditLogs'));
export const DeviceDetail = lazy(() => import('../pages/DeviceDetail'));

export interface NavigationItem { path: string; label: string; icon: ReactNode; page: ReactNode; permission?: string }

export const NAVIGATION: NavigationItem[] = [
  { path: '/', label: msg('Overview'), icon: <DashboardOutlined />, page: <Overview /> },
  { path: '/servers', label: msg('Servers'), icon: <CloudServerOutlined />, page: <Servers /> },
  { path: '/iis', label: msg('IIS Monitoring'), icon: <GlobalOutlined />, page: <Iis /> },
  { path: '/vms', label: msg('Virtual Machines'), icon: <DesktopOutlined />, page: <Vms /> },
  { path: '/disks', label: msg('Disk Monitoring'), icon: <HddOutlined />, page: <Disks /> },
  { path: '/network', label: msg('Network Monitoring'), icon: <ClusterOutlined />, page: <Network /> },
  { path: '/services', label: msg('Services'), icon: <ToolOutlined />, page: <Services /> },
  { path: '/alerts', label: msg('Alert Center'), icon: <AlertOutlined />, page: <Alerts /> },
  { path: '/analytics', label: msg('Historical Analytics'), icon: <LineChartOutlined />, page: <Analytics /> },
  { path: '/topology', label: msg('Infrastructure Topology'), icon: <ApartmentOutlined />, page: <Topology /> },
  { path: '/capacity', label: msg('Capacity Planning'), icon: <FundOutlined />, page: <Capacity /> },
  { path: '/agents', label: msg('Agent Management'), icon: <ApiOutlined />, page: <Agents /> },
  { path: '/settings', label: msg('Settings'), icon: <SettingOutlined />, page: <Settings /> },
  { path: '/audit', label: msg('Audit Logs'), icon: <AuditOutlined />, page: <AuditLogs />, permission: 'audit.read' },
];
